using System;
using System.Collections.Generic;
using System.IO;
using Microsoft.Data.Sqlite;
using RealisticRivers.Core;
using Vintagestory.API.Util;
using Vintagestory.GameContent;

namespace RealisticRivers.WorldMap
{
    /// <summary>
    /// The explored map on disk. Every chunk's picture is kept in the game's own map file, so the map is the same with and
    /// without the mod. Reading thousands of them takes long, so each square of 32 by 32 chunks is also kept as one prepared
    /// page in a folder of its own. The map file itself notes which squares changed since their page was written, whoever
    /// changed them, so a page that no longer fits is never shown: it is made again from the chunks. Used by one thread at a
    /// time.
    /// </summary>
    internal sealed class MapTileStore : IDisposable
    {
        /// <summary>The game numbers a chunk's picture by z * 2^27 + x.</summary>
        private const int XBits = 27;

        private const int PageShift = 5;

        private const string Setup = """
            CREATE TABLE IF NOT EXISTS mappiece (position integer PRIMARY KEY, data BLOB);
            CREATE TABLE IF NOT EXISTS realisticrivers_map (id TEXT);
            CREATE TABLE IF NOT EXISTS realisticrivers_changed (page INTEGER PRIMARY KEY);
            CREATE TRIGGER IF NOT EXISTS realisticrivers_written AFTER INSERT ON mappiece BEGIN
              INSERT OR REPLACE INTO realisticrivers_changed VALUES (((NEW.position >> 32) << 27) | ((NEW.position & 134217727) >> 5));
            END;
            CREATE TRIGGER IF NOT EXISTS realisticrivers_removed AFTER DELETE ON mappiece BEGIN
              INSERT OR REPLACE INTO realisticrivers_changed VALUES (((OLD.position >> 32) << 27) | ((OLD.position & 134217727) >> 5));
            END;
            """;

        private readonly string folder;
        private readonly SqliteConnection connection;
        private readonly SqliteCommand readRow;
        private readonly SqliteCommand writeTile;
        private readonly SqliteCommand clearMark;
        private readonly HashSet<long> changed = new HashSet<long>();
        private long fileVersion;

        public MapTileStore(string mapFile, string pageFolder)
        {
            folder = pageFolder;
            Directory.CreateDirectory(folder);
            connection = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = mapFile, Pooling = false }.ToString());
            connection.Open();
            Run(Setup);
            ForgetPagesOfAnotherMap();
            readRow = Command("SELECT position, data FROM mappiece WHERE position BETWEEN @from AND @to", "@from", "@to");
            writeTile = Command("INSERT OR REPLACE INTO mappiece (position, data) VALUES (@position, @data)", "@position", "@data");
            clearMark = Command("DELETE FROM realisticrivers_changed WHERE page = @page", "@page");
            fileVersion = FileVersion();
            ReadMarks();
        }

        /// <summary>The square's prepared page, or one made from its chunks; empty when nobody has seen any of it.</summary>
        public MapPage Read(int pageX, int pageZ, bool full)
        {
            if (!changed.Contains(PageKey(pageX, pageZ)))
            {
                MapPage kept = MapPageFile.Read(PathOf(pageX, pageZ), full);
                if (kept != null)
                {
                    return kept;
                }
            }

            MapPage made = null;
            InOneGo(() =>
            {
                made = Make(pageX, pageZ);
                if (!made.Empty)
                {
                    Keep(pageX, pageZ, made);
                }
            });
            return made;
        }

        /// <summary>Keeps the pictures of chunks.</summary>
        public void Write(IReadOnlyDictionary<(int X, int Z), int[]> tiles)
        {
            InOneGo(() =>
            {
                foreach (KeyValuePair<(int X, int Z), int[]> tile in tiles)
                {
                    writeTile.Parameters["@position"].Value = Position(tile.Key.X, tile.Key.Z);
                    writeTile.Parameters["@data"].Value = SerializerUtil.Serialize(new MapPieceDB { Pixels = tile.Value });
                    writeTile.ExecuteNonQuery();
                    changed.Add(PageKey(tile.Key.X >> PageShift, tile.Key.Z >> PageShift));
                }
            });
        }

        /// <summary>
        /// Keeps a page that shows every chunk written so far. If another mod wrote to the map file since
        /// <see cref="ChangedByOthers"/>, the page may lack that; it is then not kept, and made again from the chunks.
        /// </summary>
        public void Write(int pageX, int pageZ, MapPage page)
        {
            InOneGo(() =>
            {
                if (FileVersion() == fileVersion)
                {
                    Keep(pageX, pageZ, page);
                }
            });
        }

        /// <summary>Whether another mod or a command wrote to the map file since the last call.</summary>
        public bool ChangedByOthers()
        {
            long version = FileVersion();
            if (version == fileVersion)
            {
                return false;
            }

            fileVersion = version;
            ReadMarks();
            return true;
        }

        /// <summary>Whether the square's chunks changed since its page was written.</summary>
        public bool IsChanged(int pageX, int pageZ)
        {
            return changed.Contains(PageKey(pageX, pageZ));
        }

        /// <summary>Whether the map file holds no chunk at all.</summary>
        public bool IsEmpty()
        {
            using SqliteCommand command = Command("SELECT 1 FROM mappiece LIMIT 1");
            return command.ExecuteScalar() == null;
        }

        /// <summary>Has every page made again from its chunks when it is next read.</summary>
        public void ForgetPages()
        {
            foreach (string page in Directory.GetFiles(folder, "*.page"))
            {
                File.Delete(page);
            }
        }

        public void Dispose()
        {
            readRow.Dispose();
            writeTile.Dispose();
            clearMark.Dispose();
            connection.Dispose();
        }

        private static long Position(int chunkX, int chunkZ)
        {
            return ((long)chunkZ << XBits) | (uint)chunkX;
        }

        private static long PageKey(int pageX, int pageZ)
        {
            return Position(pageX, pageZ);
        }

        private string PathOf(int pageX, int pageZ)
        {
            return Path.Combine(folder, $"{pageX}_{pageZ}.page");
        }

        /// <summary>The mark goes last: if the game stops in between, the page is made again, never shown with something missing.</summary>
        private void Keep(int pageX, int pageZ, MapPage page)
        {
            MapPageFile.Write(PathOf(pageX, pageZ), page);
            clearMark.Parameters["@page"].Value = PageKey(pageX, pageZ);
            clearMark.ExecuteNonQuery();
            changed.Remove(PageKey(pageX, pageZ));
        }

        /// <summary>Keeps everyone else from writing to the map file meanwhile.</summary>
        private void InOneGo(Action work)
        {
            Run("BEGIN IMMEDIATE");
            try
            {
                work();
                Run("COMMIT");
            }
            catch
            {
                Run("ROLLBACK");
                throw;
            }
        }

        private MapPage Make(int pageX, int pageZ)
        {
            MapPage page = new MapPage();
            for (int z = 0; z < MapPage.Chunks; z++)
            {
                long start = Position(pageX << PageShift, (pageZ << PageShift) + z);
                readRow.Parameters["@from"].Value = start;
                readRow.Parameters["@to"].Value = start + MapPage.Chunks - 1;
                using SqliteDataReader rows = readRow.ExecuteReader();
                while (rows.Read())
                {
                    int[] pixels = rows.IsDBNull(1) ? null : Unpack((byte[])rows.GetValue(1));
                    if (pixels?.Length == MapPage.ChunkSize * MapPage.ChunkSize)
                    {
                        page.SetTile((int)(rows.GetInt64(0) - start), z, pixels);
                    }
                }
            }

            return page;
        }

        /// <summary>The pixels of a stored picture, or null when it is damaged: that chunk then stays blank until it is drawn again.</summary>
        private static int[] Unpack(byte[] data)
        {
            try
            {
                return SerializerUtil.Deserialize<MapPieceDB>(data)?.Pixels;
            }
            catch (Exception e) when (e is ProtoBuf.ProtoException or OverflowException or EndOfStreamException)
            {
                return null;
            }
        }

        /// <summary>A map file that was deleted or swapped for another has another id, or none; its pages are then of no use.</summary>
        private void ForgetPagesOfAnotherMap()
        {
            string idFile = Path.Combine(folder, "map.id");
            using SqliteCommand read = Command("SELECT id FROM realisticrivers_map LIMIT 1");
            string id = read.ExecuteScalar() as string;
            if (id != null && File.Exists(idFile) && File.ReadAllText(idFile) == id)
            {
                return;
            }

            ForgetPages();
            if (id == null)
            {
                id = Guid.NewGuid().ToString("N");
                Run($"INSERT INTO realisticrivers_map VALUES ('{id}')");
            }

            File.WriteAllText(idFile, id);
        }

        private void ReadMarks()
        {
            using SqliteCommand command = Command("SELECT page FROM realisticrivers_changed");
            using SqliteDataReader rows = command.ExecuteReader();
            while (rows.Read())
            {
                changed.Add(rows.GetInt64(0));
            }
        }

        private long FileVersion()
        {
            using SqliteCommand command = Command("PRAGMA data_version");
            return (long)command.ExecuteScalar();
        }

        private void Run(string sql)
        {
            using SqliteCommand command = Command(sql);
            command.ExecuteNonQuery();
        }

        private SqliteCommand Command(string sql, params string[] parameters)
        {
            SqliteCommand command = connection.CreateCommand();
            command.CommandText = sql;
            foreach (string name in parameters)
            {
                command.Parameters.Add(new SqliteParameter { ParameterName = name });
            }

            return command;
        }
    }
}
