using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using RealisticRivers.Core;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;
using Vintagestory.API.Config;
using Vintagestory.API.MathTools;
using Vintagestory.GameContent;

namespace RealisticRivers.WorldMap
{
    /// <summary>
    /// The terrain layer of the minimap and the world map, in place of the game's, whose pictures of chunks it keeps using.
    /// The game looks for chunks to draw only where the open map shows some it does not have yet, and keeps a texture for
    /// every 3 by 3 chunks. Here a chunk column is drawn as soon as it arrives, map open or not, and the map is shown as
    /// pages of 32 by 32 chunks, at a quarter of the size when zoomed out.
    /// </summary>
    public sealed class PagedMapLayer : ChunkMapLayer
    {
        private const int ChunkSize = GlobalConstants.ChunkSize;

        /// <summary>Chunk layers above this belong to another dimension, such as a moving ship's.</summary>
        private const int DimensionLayers = 1024;

        // Not in a source; chosen so that work in the background comes in short turns and the map never holds up a frame.
        private const long TurnMs = 40;
        private const long UploadMs = 3;
        private const long ReuploadMs = 150;
        private const long ChangeDelayMs = 300;
        private const long RetryMs = 500;
        private const int MostTries = 20;
        private const long SaveTilesMs = 4000;
        private const int SaveTilesCount = 200;
        private const long SavePageMs = 20000;
        private const long KeepPicturesMs = 5000;
        private const long KeepTexturesMs = 10000;
        private const int SpareFullTextures = 16;
        private const int SpareSmallTextures = 512;
        private const int MostFailures = 10;

        /// <summary>Below this many screen pixels a block the small pictures, one pixel for 4 blocks, are shown.</summary>
        private const double SmallBelow = 0.4;

        private readonly ICoreClientAPI capi;
        private readonly int layers;
        private readonly MapDrawQueue queue = new MapDrawQueue();
        private readonly ConcurrentDictionary<long, PageOnMap> pages = new ConcurrentDictionary<long, PageOnMap>();

        /// <summary>Held by the map thread while it works, so that the world closes only between two turns.</summary>
        private readonly object working = new object();

        // Used by the map thread alone, or while it is held off.
        private readonly Dictionary<(int X, int Z), int[]> unsavedTiles = new Dictionary<(int X, int Z), int[]>();
        private readonly Dictionary<long, int> tries = new Dictionary<long, int>();
        private MapTileStore store;
        private bool started;
        private long tilesUnsavedSince;
        private long checkedAt;
        private int failures;

        private volatile bool stopping;
        private volatile bool redraw;
        private volatile View view;
        private long texturesCheckedAt;

        // For the status command.
        private int drawn;
        private long drawnTicks;
        private int loaded;
        private long loadedTicks;

        public PagedMapLayer(ICoreAPI api, IWorldMapManager mapSink)
            : base(api, mapSink)
        {
            capi = (ICoreClientAPI)api;
            layers = api.World.BlockAccessor.MapSizeY / ChunkSize;
            api.Event.ChunkDirty += OnChunkDirty;
            capi.ChatCommands.GetOrCreate("map").BeginSubCommand("redraw").HandleWith(_ =>
            {
                redraw = true;
                return TextCommandResult.Success("Redrawing the map...");
            }).EndSubCommand()
                .BeginSubCommand("status").WithDescription("What the map is doing").HandleWith(_ => TextCommandResult.Success(Status())).EndSubCommand();
        }

        /// <summary>What the map is doing, for the status command.</summary>
        private string Status()
        {
            int full = pages.Values.Count(page => page.Full.Uploaded);
            int small = pages.Values.Count(page => page.Small.Uploaded);
            return $"Map: {drawn} chunks drawn ({Average(drawnTicks, drawn):0.00} ms each), {queue.Count} waiting; "
                + $"{loaded} pages loaded ({Average(loadedTicks, loaded):0.0} ms each); on the graphics card {full} full and {small} small pages"
                + $" (about {((full * 5.6) + (small * 0.35)):0} MB); {failures} failures.";
        }

        public override void OnViewChangedClient(List<FastVec2i> nowVisible, List<FastVec2i> nowHidden)
        {
            // The view is taken from the map itself when it is rendered.
        }

        public override void OnMapClosedClient()
        {
            base.OnMapClosedClient();
            view = null;
        }

        public override void Render(GuiElementMap mapElem, float dt)
        {
            if (!Active)
            {
                view = null;
                return;
            }

            Cuboidd shown = mapElem.CurrentBlockViewBounds;
            double scale = mapElem.Bounds.InnerWidth / shown.Width;
            View now = new View(shown, scale >= SmallBelow);
            view = now;
            long time = capi.ElapsedMilliseconds;
            for (int z = now.MinZ; z <= now.MaxZ; z++)
            {
                for (int x = now.MinX; x <= now.MaxX; x++)
                {
                    if (!pages.TryGetValue(CellKey.Of(x, z), out PageOnMap page) || page.Blank)
                    {
                        continue;
                    }

                    PageTexture wanted = now.Full ? page.Full : page.Small;
                    wanted.SeenAt = time;
                    PageTexture texture = wanted.Uploaded ? wanted : now.Full ? page.Small : page.Full;
                    if (!texture.Uploaded)
                    {
                        continue;
                    }

                    // Whole screen pixels on both sides, so that neighbouring pages meet without a gap.
                    double left = Math.Floor(mapElem.Bounds.renderX + (((x * (double)MapPage.Size) - shown.X1) * scale));
                    double top = Math.Floor(mapElem.Bounds.renderY + (((z * (double)MapPage.Size) - shown.Z1) * scale));
                    double right = Math.Floor(mapElem.Bounds.renderX + ((((x + 1) * (double)MapPage.Size) - shown.X1) * scale));
                    double bottom = Math.Floor(mapElem.Bounds.renderY + ((((z + 1) * (double)MapPage.Size) - shown.Z1) * scale));
                    capi.Render.Render2DTexture(texture.TextureId, (float)left, (float)top, (float)(right - left), (float)(bottom - top));
                }
            }
        }

        /// <summary>Main thread: puts finished pictures of pages in view on the graphics card, nearest to the middle first.</summary>
        public override void OnTick(float dt)
        {
            long now = capi.ElapsedMilliseconds;
            View shown = view;
            if (shown != null)
            {
                Stopwatch watch = Stopwatch.StartNew();
                foreach ((int x, int z) in shown.NearestFirst())
                {
                    if (watch.ElapsedMilliseconds >= UploadMs)
                    {
                        break;
                    }

                    if (pages.TryGetValue(CellKey.Of(x, z), out PageOnMap page))
                    {
                        Upload(page, shown.Full, now);
                    }
                }
            }

            if (now - texturesCheckedAt > 1000)
            {
                texturesCheckedAt = now;
                FreeTextures(page => page.Full, SpareFullTextures, now);
                FreeTextures(page => page.Small, SpareSmallTextures, now);
            }
        }

        /// <summary>The map thread's turn.</summary>
        public override void OnOffThreadTick(float dt)
        {
            if (stopping || failures >= MostFailures)
            {
                return;
            }

            lock (working)
            {
                if (stopping)
                {
                    return;
                }

                try
                {
                    Work(capi.ElapsedMilliseconds);
                }
                catch (Exception e)
                {
                    failures++;
                    capi.Logger.Warning("[realisticrivers] The map could not be drawn or saved ({0} of {1}): {2}", failures, MostFailures, e);
                }
            }
        }

        public override void OnShutDown()
        {
            api.Event.ChunkDirty -= OnChunkDirty;
            stopping = true;
            lock (working)
            {
                try
                {
                    if (store != null)
                    {
                        SaveTiles();
                        foreach (PageOnMap page in pages.Values.Where(page => page.Unsaved))
                        {
                            SavePage(page);
                        }
                    }
                }
                catch (Exception e)
                {
                    capi.Logger.Warning("[realisticrivers] The last of the map could not be saved: {0}", e);
                }

                store?.Dispose();
                store = null;
            }

            base.OnShutDown();
        }

        public override void Dispose()
        {
            foreach (PageOnMap page in pages.Values)
            {
                page.Full.Free();
                page.Small.Free();
            }

            pages.Clear();
            base.Dispose();
        }

        private static double Average(long ticks, int count)
        {
            return ticks * 1000.0 / Stopwatch.Frequency / Math.Max(1, count);
        }

        private void OnChunkDirty(Vec3i chunk, IWorldChunk data, EnumChunkDirtyReason reason)
        {
            if (chunk.Y >= DimensionLayers)
            {
                return;
            }

            if (reason == EnumChunkDirtyReason.MarkedDirty)
            {
                queue.Changed(chunk.X, chunk.Z, capi.ElapsedMilliseconds + ChangeDelayMs);
            }
            else
            {
                queue.Arrived(chunk.X, chunk.Z, capi.ElapsedMilliseconds);
            }
        }

        private void Work(long now)
        {
            if (!started)
            {
                started = true;
                string folder = Path.Combine(GamePaths.DataPath, "ModData", "realisticrivers", "map", api.World.SavegameIdentifier);
                store = new MapTileStore(getMapDbFilePath(), folder);
                QueueColumnsInSight(now);
            }

            if (redraw)
            {
                redraw = false;
                RedrawEverything(now);
            }
            else if (now - checkedAt > 1000)
            {
                checkedAt = now;
                TakeOverChangesOfOthers(now);
                ReleasePictures(now);
            }

            // The time a turn has run, not the time of day: opening the map must not wait for hundreds of new chunks.
            Stopwatch turn = Stopwatch.StartNew();
            LoadPagesInView(turn, now);
            turn.Restart();
            while (turn.ElapsedMilliseconds < TurnMs && !stopping && queue.TryTake(now, out int chunkX, out int chunkZ, out bool changed))
            {
                DrawColumn(chunkX, chunkZ, changed, now);
            }

            if (unsavedTiles.Count >= SaveTilesCount || (unsavedTiles.Count > 0 && now - tilesUnsavedSince > SaveTilesMs))
            {
                SaveTiles();
            }

            PageOnMap due = pages.Values.FirstOrDefault(page => page.Unsaved && now - page.UnsavedSince > SavePageMs);
            if (due != null)
            {
                SaveTiles();
                SavePage(due);
            }
        }

        /// <summary>Chunks that arrived before this layer was made announced themselves to nobody.</summary>
        private void QueueColumnsInSight(long now)
        {
            EntityPos player = capi.World.Player.Entity.Pos;
            int centreX = (int)player.X / ChunkSize;
            int centreZ = (int)player.Z / ChunkSize;
            int reach = (capi.World.Player.WorldData.DesiredViewDistance / ChunkSize) + 1;
            for (int ring = 0; ring <= reach; ring++)
            {
                for (int x = -ring; x <= ring; x++)
                {
                    for (int z = -ring; z <= ring; z++)
                    {
                        if (Math.Max(Math.Abs(x), Math.Abs(z)) == ring && capi.World.BlockAccessor.GetMapChunk(centreX + x, centreZ + z) != null)
                        {
                            queue.Arrived(centreX + x, centreZ + z, now);
                        }
                    }
                }
            }
        }

        private void DrawColumn(int chunkX, int chunkZ, bool changed, long now)
        {
            long key = CellKey.Of(chunkX, chunkZ);
            IBlockAccessor blocks = capi.World.BlockAccessor;
            if (!InWorld(chunkX, chunkZ))
            {
                return;
            }

            long start = Stopwatch.GetTimestamp();
            IMapChunk mapChunk = blocks.GetMapChunk(chunkX, chunkZ);
            int[] tile = mapChunk == null ? null : GenerateChunkImage(new FastVec2i(chunkX, chunkZ), mapChunk, ShowsRealColours());
            if (tile == null)
            {
                // Part of the column is still on its way, or it was unloaded meanwhile.
                int tried = tries.GetValueOrDefault(key) + 1;
                bool any = mapChunk != null || blocks.GetChunk(chunkX, 0, chunkZ) != null;
                if (any && tried < MostTries)
                {
                    tries[key] = tried;
                    queue.Again(chunkX, chunkZ, now + RetryMs, changed);
                }
                else
                {
                    tries.Remove(key);
                    queue.Finished(chunkX, chunkZ, true);
                }

                return;
            }

            tries.Remove(key);
            queue.Finished(chunkX, chunkZ, MapDrawQueue.Neighbours.All(step => IsComplete(chunkX + step.X, chunkZ + step.Z)));
            PageOnMap page = PageAt(Math.DivRem(chunkX, MapPage.Chunks, out int insideX), Math.DivRem(chunkZ, MapPage.Chunks, out int insideZ));
            NeedPictures(page, true, now);
            bool different;
            lock (page.Gate)
            {
                different = page.Page.SetTile(insideX, insideZ, tile);
            }

            if (different)
            {
                page.Blank = false;
                page.MarkStale();
                if (!page.Unsaved)
                {
                    page.Unsaved = true;
                    page.UnsavedSince = now;
                }

                if (unsavedTiles.Count == 0)
                {
                    tilesUnsavedSince = now;
                }

                unsavedTiles[(chunkX, chunkZ)] = tile;
                if (changed)
                {
                    queue.Spread(chunkX, chunkZ, now);
                }
            }

            drawn++;
            drawnTicks += Stopwatch.GetTimestamp() - start;
        }

        /// <summary>The same rule as the game's own map.</summary>
        private bool ShowsRealColours()
        {
            return api.World.Config.GetAsBool("colorAccurateWorldmap") || capi.World.Player.Privileges.Contains("colorAccurateWorldmap");
        }

        /// <summary>Whether all of a column has reached the player; true outside the world, where nothing will come.</summary>
        private bool IsComplete(int chunkX, int chunkZ)
        {
            IBlockAccessor blocks = capi.World.BlockAccessor;
            if (!InWorld(chunkX, chunkZ))
            {
                return true;
            }

            if (blocks.GetMapChunk(chunkX, chunkZ) == null)
            {
                return false;
            }

            for (int y = 0; y < layers; y++)
            {
                if (blocks.GetChunk(chunkX, y, chunkZ) is not IClientChunk { LoadedFromServer: true })
                {
                    return false;
                }
            }

            return true;
        }

        private bool InWorld(int chunkX, int chunkZ)
        {
            IBlockAccessor blocks = capi.World.BlockAccessor;
            return chunkX >= 0 && chunkZ >= 0 && chunkX < blocks.MapSizeX / ChunkSize && chunkZ < blocks.MapSizeZ / ChunkSize;
        }

        private PageOnMap PageAt(int x, int z)
        {
            return pages.GetOrAdd(CellKey.Of(x, z), static (_, at) => new PageOnMap(at.x, at.z), (x, z));
        }

        /// <summary>Has a page's pictures in memory: the small one at least, or both.</summary>
        private void NeedPictures(PageOnMap page, bool full, long now)
        {
            page.UsedAt = now;
            MapPage held = page.Page;
            if (held != null && (held.Empty || (held.Small != null && (held.Full != null || !full))))
            {
                return;
            }

            // Everything drawn here is in the store first, so that what comes back lacks nothing.
            if (page.Unsaved)
            {
                SaveTiles();
            }

            long start = Stopwatch.GetTimestamp();
            MapPage read = store.Read(page.X, page.Z, full);
            if (!full)
            {
                read.ReleaseFull();
            }

            lock (page.Gate)
            {
                held?.Release();
                page.Page = read;
            }

            page.Blank = read.Empty;
            loaded++;
            loadedTicks += Stopwatch.GetTimestamp() - start;
        }

        private void LoadPagesInView(Stopwatch turn, long now)
        {
            View shown = view;
            if (shown == null)
            {
                return;
            }

            foreach ((int x, int z) in shown.NearestFirst())
            {
                if (turn.ElapsedMilliseconds >= TurnMs || stopping)
                {
                    return;
                }

                if (x < 0 || z < 0)
                {
                    continue;
                }

                PageOnMap page = PageAt(x, z);
                if (!page.Blank && (shown.Full ? page.Full : page.Small).Stale)
                {
                    NeedPictures(page, shown.Full, now);
                }
            }
        }

        private void Upload(PageOnMap page, bool full, long now)
        {
            PageTexture texture = full ? page.Full : page.Small;
            if (page.Blank)
            {
                texture.Free();
                return;
            }

            if (!texture.Stale || (texture.Uploaded && now - texture.UploadedAt < ReuploadMs))
            {
                return;
            }

            lock (page.Gate)
            {
                int[] pixels = full ? page.Page?.Full : page.Page?.Small;
                if (pixels != null)
                {
                    texture.Upload(capi, pixels, now);
                }
            }
        }

        private void FreeTextures(System.Func<PageOnMap, PageTexture> size, int spare, long now)
        {
            foreach (PageTexture texture in pages.Values.Select(size)
                .Where(texture => texture.Uploaded && now - texture.SeenAt > KeepTexturesMs)
                .OrderByDescending(texture => texture.SeenAt).Skip(spare))
            {
                texture.Free();
            }
        }

        private void SaveTiles()
        {
            if (unsavedTiles.Count > 0)
            {
                store.Write(unsavedTiles);
                unsavedTiles.Clear();
            }
        }

        private void SavePage(PageOnMap page)
        {
            page.Unsaved = false;
            if (page.Page?.Full != null)
            {
                store.Write(page.X, page.Z, page.Page);
            }
        }

        /// <summary>Frees pictures that are on disk and were not needed for a while. Textures stay.</summary>
        private void ReleasePictures(long now)
        {
            foreach (PageOnMap page in pages.Values)
            {
                if (page.Page?.Small != null && !page.Unsaved && now - page.UsedAt > KeepPicturesMs)
                {
                    lock (page.Gate)
                    {
                        page.Page.Release();
                    }
                }
            }
        }

        /// <summary>Another mod may add to the map file, and a command empties it: pages it touched are read again.</summary>
        private void TakeOverChangesOfOthers(long now)
        {
            if (!store.ChangedByOthers())
            {
                return;
            }

            SaveTiles();
            foreach (PageOnMap page in pages.Values.Where(page => store.IsChanged(page.X, page.Z)))
            {
                ReadAgain(page);
            }

            if (store.IsEmpty())
            {
                QueueColumnsInSight(now);
            }
        }

        private void RedrawEverything(long now)
        {
            SaveTiles();
            store.ForgetPages();
            foreach (PageOnMap page in pages.Values)
            {
                ReadAgain(page);
            }

            QueueColumnsInSight(now);
        }

        private static void ReadAgain(PageOnMap page)
        {
            lock (page.Gate)
            {
                page.Page?.Release();
                page.Page = null;
            }

            page.Unsaved = false;
            page.Blank = false;
            page.MarkStale();
        }

        /// <summary>The pages the open map shows, with one more all around so that they are there when the map moves.</summary>
        private sealed class View
        {
            public readonly int MinX;
            public readonly int MinZ;
            public readonly int MaxX;
            public readonly int MaxZ;

            /// <summary>Whether the full pictures are shown, or the small ones.</summary>
            public readonly bool Full;

            public View(Cuboidd blocks, bool full)
            {
                MinX = (int)Math.Floor(blocks.X1 / MapPage.Size);
                MinZ = (int)Math.Floor(blocks.Z1 / MapPage.Size);
                MaxX = (int)Math.Floor(blocks.X2 / MapPage.Size);
                MaxZ = (int)Math.Floor(blocks.Z2 / MapPage.Size);
                Full = full;
            }

            public IEnumerable<(int X, int Z)> NearestFirst()
            {
                double middleX = (MinX + MaxX) / 2.0;
                double middleZ = (MinZ + MaxZ) / 2.0;
                return from z in Enumerable.Range(MinZ - 1, MaxZ - MinZ + 3)
                       from x in Enumerable.Range(MinX - 1, MaxX - MinX + 3)
                       orderby Math.Max(Math.Abs(x - middleX), Math.Abs(z - middleZ))
                       select (x, z);
            }
        }
    }
}
