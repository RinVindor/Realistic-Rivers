using System;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using Vintagestory.API.Common;

namespace RealisticRivers.Compat
{
    /// <summary>
    /// Lets Farseer 1.4.0 (built for game 1.22) start on game 1.23. Farseer keeps far terrain in a small database and
    /// creates its <c>region</c> table in <c>FarRegionDB.CreateTablesIfNotExists(SqliteConnection)</c>, which overrode the
    /// game's 1.22 method of that shape. In 1.23 the game's method takes no arguments, so Farseer's is never called, the
    /// table is never made and Farseer stops at start ("no such table: region"). This calls Farseer's own method just
    /// before it prepares its queries. It steps aside by itself once Farseer overrides the game's current method, or
    /// where the game still calls Farseer's (1.22), and does nothing without Farseer.
    /// </summary>
    public class FarseerTableFix : ModSystem
    {
        public const string HarmonyId = "realisticrivers.farseer";
        private const string DatabaseTypeName = "Farseer.Server.FarRegionDB";
        private const string CreateTablesName = "CreateTablesIfNotExists";

        private static MethodInfo createTables;
        private static FieldInfo connectionField;
        private static ILogger logger;
        private Harmony harmony;

        public override bool ShouldLoad(EnumAppSide forSide)
        {
            return forSide == EnumAppSide.Server;
        }

        /// <summary>Before any mod's server start (Farseer opens its database there).</summary>
        public override double ExecuteOrder()
        {
            return 0;
        }

        public override void Start(ICoreAPI api)
        {
            harmony = Apply(api.Logger);
        }

        /// <summary>Patches Farseer if it needs the fix; the Harmony instance used, or null when nothing was patched.</summary>
        public static Harmony Apply(ILogger log)
        {
            // Q14: Farseer is optional and not referenced; found by name. Remove this file once Farseer supports 1.23.
            // Q4: Farseer.Server.FarRegionDB.OnOpened / CreateTablesIfNotExists(SqliteConnection) (Farseer 1.4.0) and
            // SQLiteDBConnection.sqliteConn (protected), checked on game 1.23.0-pre4. Looked up once; missing = no fix.
            Type database = AccessTools.TypeByName(DatabaseTypeName);
            if (database == null)
            {
                return null;
            }

            Type gameBase = typeof(SQLiteDBConnection);
            MethodInfo farseerCreate = database.GetMethods(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly)
                .FirstOrDefault(m => m.Name == CreateTablesName && m.GetParameters().Length == 1);
            MethodInfo onOpened = AccessTools.DeclaredMethod(database, "OnOpened", Type.EmptyTypes);
            FieldInfo connection = AccessTools.Field(gameBase, "sqliteConn");
            if (farseerCreate == null || onOpened == null || connection == null)
            {
                return null;
            }

            Type[] farseerParameters = farseerCreate.GetParameters().Select(p => p.ParameterType).ToArray();
            bool gameCallsIt = AccessTools.DeclaredMethod(gameBase, CreateTablesName, farseerParameters) != null;
            bool farseerFixed = database.GetMethods(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly)
                .Any(m => m.Name == CreateTablesName && m.GetBaseDefinition().DeclaringType == gameBase);
            if (gameCallsIt || farseerFixed || !connection.FieldType.IsAssignableFrom(farseerParameters[0]) && !farseerParameters[0].IsAssignableFrom(connection.FieldType))
            {
                return null;
            }

            createTables = farseerCreate;
            connectionField = connection;
            logger = log;
            var patcher = new Harmony(HarmonyId);
            patcher.Patch(onOpened, prefix: new HarmonyMethod(typeof(FarseerTableFix), nameof(OnOpenedPrefix)));
            log.Notification("[realisticrivers] Farseer was made for game 1.22 and would not create its region table on this game version; Realistic Rivers creates it for Farseer.");
            return patcher;
        }

        /// <summary>Prefix for <c>FarRegionDB.OnOpened</c>: create Farseer's tables before it prepares its queries on them.</summary>
        public static void OnOpenedPrefix(object __instance)
        {
            try
            {
                createTables?.Invoke(__instance, new[] { connectionField?.GetValue(__instance) });
            }
            catch (Exception exception)
            {
                logger?.Warning("[realisticrivers] Could not create Farseer's region table: {0}", exception.InnerException?.Message ?? exception.Message);
            }
        }

        public override void Dispose()
        {
            harmony?.UnpatchAll(HarmonyId);
            harmony = null;
            createTables = null;
            connectionField = null;
            logger = null;
        }
    }
}
