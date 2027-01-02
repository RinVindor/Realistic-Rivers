using System;
using RealisticRivers.Core;
using Vintagestory.API.Client;

namespace RealisticRivers.WorldMap
{
    /// <summary>
    /// One page of the map while the game runs. The map thread alone changes the pictures and does so under
    /// <see cref="Gate"/>; the main thread alone touches the textures, and holds the gate while it uploads a picture.
    /// </summary>
    internal sealed class PageOnMap
    {
        public readonly int X;
        public readonly int Z;
        public readonly object Gate = new object();

        /// <summary>The pictures; null until they are first needed.</summary>
        public MapPage Page;

        /// <summary>Whether the page was looked up and nobody has seen any of it.</summary>
        public volatile bool Blank;

        /// <summary>When the map thread last needed the full picture.</summary>
        public long UsedAt;

        /// <summary>Whether the page on disk lacks something drawn here, and since when.</summary>
        public bool Unsaved;
        public long UnsavedSince;

        public readonly PageTexture Full = new PageTexture(MapPage.Size);
        public readonly PageTexture Small = new PageTexture(MapPage.SmallSize);

        public PageOnMap(int x, int z)
        {
            X = x;
            Z = z;
        }

        /// <summary>Notes that the textures no longer show the pictures.</summary>
        public void MarkStale()
        {
            Full.Stale = true;
            Small.Stale = true;
        }
    }

    /// <summary>A page's picture on the graphics card, at one of its two sizes.</summary>
    internal sealed class PageTexture
    {
        private readonly int size;
        private LoadedTexture texture;

        public PageTexture(int size)
        {
            this.size = size;
        }

        /// <summary>Whether the texture is missing or shows an older picture.</summary>
        public volatile bool Stale = true;

        public bool Uploaded => texture != null;

        public int TextureId => texture.TextureId;

        public long UploadedAt { get; private set; }

        /// <summary>When the page was last in view at this size.</summary>
        public long SeenAt { get; set; }

        public void Upload(ICoreClientAPI capi, int[] pixels, long now)
        {
            Stale = false;
            texture ??= new LoadedTexture(capi, 0, size, size);
            capi.Render.LoadOrUpdateTextureFromRgba(pixels, false, 1, ref texture);
            capi.Render.BindTexture2d(texture.TextureId);
            capi.Render.GlGenerateTex2DMipmaps();
            UploadedAt = now;
        }

        public void Free()
        {
            texture?.Dispose();
            texture = null;
            Stale = true;
        }
    }
}
