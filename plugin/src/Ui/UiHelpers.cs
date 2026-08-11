using UnityEngine;

namespace Sitrep.Ui
{
    internal static class UiColors
    {
        public static readonly Color BgCockpit = Hex(0x050a08, 0.78f);
        public static readonly Color BgPanel = Hex(0x07100d, 0.94f);
        public static readonly Color BgPanelRaised = Hex(0x101c17, 0.92f);
        public static readonly Color BorderSubtle = Hex(0x20342a, 0.92f);
        public static readonly Color BorderPanel = Hex(0x294234, 0.96f);
        public static readonly Color HudGreen = Hex(0x70b58b);
        public static readonly Color HudGreenDim = Hex(0x2b8f61);
        public static readonly Color HudAmber = Hex(0xc99b57);
        public static readonly Color HudRed = Hex(0xc76565);
        public static readonly Color TextPrimary = Hex(0xd6e3d8);
        public static readonly Color TextSecondary = Hex(0x9aaa9e);
        public static readonly Color TextMuted = Hex(0x647169);
        public static readonly Color GlowGreen = new Color(0.44f, 0.71f, 0.55f, 0.10f);
        public static readonly Color GlowAmber = new Color(0.79f, 0.61f, 0.34f, 0.10f);

        public static readonly Color BgHeader = Hex(0x07100d, 0.96f);
        public static readonly Color BgInset = Hex(0x0b1511, 0.90f);
        public static readonly Color SelectionBg = Hex(0x183326, 0.94f);
        public static readonly Color HoverBg = Hex(0x15251d, 0.92f);

        private static Color Hex(int rgb, float alpha = 1f)
        {
            float r = ((rgb >> 16) & 0xFF) / 255f;
            float g = ((rgb >> 8) & 0xFF) / 255f;
            float b = (rgb & 0xFF) / 255f;
            return new Color(r, g, b, alpha);
        }
    }

    internal static class TextureFactory
    {
        // Keyed by (bg, border, borderPx): the look differs per call site, so a single
        // shared cache would hand the wrong sprite to every caller after the first.
        private static readonly System.Collections.Generic.Dictionary<(Color, Color, int), Sprite> _framedSprites =
            new System.Collections.Generic.Dictionary<(Color, Color, int), Sprite>();
        private static Texture2D _cachedScanline;
        private static Texture2D _cachedFrostedGlass;
        private static Texture2D _cachedCircle8;
        private static Texture2D _cachedCircle14;
        private static Texture2D _cachedSpeaker;
        private static Texture2D _cachedFavoriteOutline;
        private static Texture2D _cachedFavoriteFilled;

        /// <summary>
        /// Compensation for the canvas's default referencePixelsPerUnit of 100:
        /// a sliced Image renders its sprite border at borderTexels * (refPPU /
        /// spritePPU) canvas units, so a PPU = 1 sprite's border balloons 100x.
        /// Assign this to Image.pixelsPerUnitMultiplier on every Image using a
        /// framed sprite to bring the border back to exactly borderPx canvas units.
        /// </summary>
        public const float FramedPpuMultiplier = 100f;

        /// <summary>
        /// 9-slice framed sprite: solid fill with a border that is exactly borderPx
        /// canvas units thick at any rect size (pixels-per-unit = 1, so one texel maps
        /// to one canvas unit). With Image.Type.Sliced the border can never stretch
        /// into (and swallow) the content padding the way a stretched RawImage frame
        /// did. PPU = 100 would shrink a borderPx bezel to borderPx/100 units,
        /// rendering frames effectively invisible. Used for panel frames and to give
        /// input fields a visible bezel so they read as editable.
        /// </summary>
        public static Sprite CreateFramedSprite(Color bgColor, Color borderColor, int borderPx = 2)
        {
            var key = (bgColor, borderColor, borderPx);
            if (_framedSprites.TryGetValue(key, out var cached))
                return cached;

            const int size = 32;
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, false);
            tex.filterMode = FilterMode.Bilinear;
            tex.wrapMode = TextureWrapMode.Clamp;

            var pixels = new Color[size * size];
            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    bool onBorder = x < borderPx || x >= size - borderPx ||
                                    y < borderPx || y >= size - borderPx;
                    pixels[y * size + x] = onBorder ? borderColor : bgColor;
                }
            }

            tex.SetPixels(pixels);
            tex.Apply();

            var border = new Vector4(borderPx, borderPx, borderPx, borderPx);
            var sprite = Sprite.Create(tex, new Rect(0f, 0f, size, size),
                new Vector2(0.5f, 0.5f), 1f, 0, SpriteMeshType.FullRect, border);
            _framedSprites[key] = sprite;
            return sprite;
        }

        public static Texture2D CreateScanlineTexture(int width, int height, float lineThickness = 2f, float lineSpacing = 4f)
        {
            if (_cachedScanline == null)
            {
                var tex = new Texture2D(width, height, TextureFormat.RGBA32, false);
                tex.filterMode = FilterMode.Point;
                tex.wrapMode = TextureWrapMode.Repeat;

                var pixels = new Color[width * height];
                var dark = new Color(0, 0, 0, 0.06f);
                var clear = new Color(0, 0, 0, 0);

                for (int y = 0; y < height; y++)
                {
                    float rowInPattern = y % (lineThickness + lineSpacing);
                    Color c = rowInPattern < lineThickness ? dark : clear;
                    for (int x = 0; x < width; x++)
                        pixels[y * width + x] = c;
                }

                tex.SetPixels(pixels);
                tex.Apply();
                _cachedScanline = tex;
            }
            return _cachedScanline;
        }

        public static Texture2D CreateFrostedGlassTexture(int width, int height)
        {
            if (_cachedFrostedGlass == null)
            {
                var tex = new Texture2D(width, height, TextureFormat.RGBA32, false);
                tex.filterMode = FilterMode.Bilinear;
                tex.wrapMode = TextureWrapMode.Clamp;

                var pixels = new Color[width * height];
                var noise = new System.Random(42);
                for (int i = 0; i < pixels.Length; i++)
                {
                    float n = (float)noise.NextDouble() * 0.04f;
                    pixels[i] = new Color(0.03f + n, 0.04f + n, 0.08f + n, 0.85f);
                }

                tex.SetPixels(pixels);
                tex.Apply();
                _cachedFrostedGlass = tex;
            }
            return _cachedFrostedGlass;
        }

        public static Texture2D CreateCircleTexture(int diameter)
        {
            if (diameter == 8 && _cachedCircle8 != null)
                return _cachedCircle8;
            if (diameter == 14 && _cachedCircle14 != null)
                return _cachedCircle14;

            var tex = new Texture2D(diameter, diameter, TextureFormat.RGBA32, false);
            tex.filterMode = FilterMode.Bilinear;
            tex.wrapMode = TextureWrapMode.Clamp;

            var pixels = new Color[diameter * diameter];
            float radius = diameter * 0.5f;
            float center = radius;

            for (int y = 0; y < diameter; y++)
            {
                for (int x = 0; x < diameter; x++)
                {
                    float dx = x - center + 0.5f;
                    float dy = y - center + 0.5f;
                    float dist = Mathf.Sqrt(dx * dx + dy * dy);
                    float alpha = Mathf.Clamp01(1f - (dist - radius + 1f));
                    pixels[y * diameter + x] = new Color(1, 1, 1, alpha);
                }
            }

            tex.SetPixels(pixels);
            tex.Apply();

            if (diameter == 8) _cachedCircle8 = tex;
            else if (diameter == 14) _cachedCircle14 = tex;

            return tex;
        }

        /// <summary>Small speaker glyph used for per-row voice preview buttons.</summary>
        public static Texture2D CreateSpeakerTexture()
        {
            if (_cachedSpeaker != null)
                return _cachedSpeaker;

            const int size = 16;
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, false);
            tex.filterMode = FilterMode.Bilinear;
            tex.wrapMode = TextureWrapMode.Clamp;

            var pixels = new Color[size * size];
            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    bool on = false;
                    // speaker body
                    if (x >= 1 && x <= 4 && y >= 5 && y <= 10)
                        on = true;
                    // flared cone, capped so it never reaches full height
                    else if (x >= 5 && x <= 11)
                    {
                        int half = Mathf.Min(2 + (x - 4), 7);
                        if (Mathf.Abs(y - 7.5f) <= half)
                            on = true;
                    }
                    pixels[y * size + x] = on ? Color.white : new Color(1, 1, 1, 0);
                }
            }

            tex.SetPixels(pixels);
            tex.Apply();
            _cachedSpeaker = tex;
            return tex;
        }

        /// <summary>Procedural favorite glyph so filled and outline states do not
        /// depend on the active TMP font containing star characters.</summary>
        public static Texture2D CreateFavoriteTexture(bool filled)
        {
            if (filled && _cachedFavoriteFilled != null) return _cachedFavoriteFilled;
            if (!filled && _cachedFavoriteOutline != null) return _cachedFavoriteOutline;

            const int size = 16;
            var vertices = new Vector2[10];
            for (int i = 0; i < vertices.Length; i++)
            {
                float angle = -Mathf.PI * 0.5f + i * Mathf.PI / 5f;
                float radius = i % 2 == 0 ? 7f : 3.1f;
                vertices[i] = new Vector2(7.5f + Mathf.Cos(angle) * radius,
                    7.5f + Mathf.Sin(angle) * radius);
            }

            var mask = new bool[size * size];
            for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
                mask[y * size + x] = PointInPolygon(new Vector2(x + 0.5f, y + 0.5f), vertices);

            var pixels = new Color[size * size];
            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    bool inside = mask[y * size + x];
                    bool edge = inside && HasOutsideNeighbor(mask, size, x, y);
                    pixels[y * size + x] = inside && (filled || edge)
                        ? Color.white
                        : new Color(1f, 1f, 1f, 0f);
                }
            }

            var tex = new Texture2D(size, size, TextureFormat.RGBA32, false);
            tex.filterMode = FilterMode.Bilinear;
            tex.wrapMode = TextureWrapMode.Clamp;
            tex.SetPixels(pixels);
            tex.Apply();
            if (filled) _cachedFavoriteFilled = tex;
            else _cachedFavoriteOutline = tex;
            return tex;
        }

        private static bool PointInPolygon(Vector2 point, Vector2[] vertices)
        {
            bool inside = false;
            for (int i = 0, j = vertices.Length - 1; i < vertices.Length; j = i++)
            {
                Vector2 a = vertices[i];
                Vector2 b = vertices[j];
                bool crosses = (a.y > point.y) != (b.y > point.y) &&
                    point.x < (b.x - a.x) * (point.y - a.y) / (b.y - a.y) + a.x;
                if (crosses) inside = !inside;
            }
            return inside;
        }

        private static bool HasOutsideNeighbor(bool[] mask, int size, int x, int y)
        {
            for (int oy = -1; oy <= 1; oy++)
            for (int ox = -1; ox <= 1; ox++)
            {
                if (ox == 0 && oy == 0) continue;
                int nx = x + ox;
                int ny = y + oy;
                if (nx < 0 || nx >= size || ny < 0 || ny >= size || !mask[ny * size + nx])
                    return true;
            }
            return false;
        }
    }

    internal static class ColorExtensions
    {
        public static string ToHex(this Color c)
        {
            int r = Mathf.RoundToInt(c.r * 255);
            int g = Mathf.RoundToInt(c.g * 255);
            int b = Mathf.RoundToInt(c.b * 255);
            return $"{r:X2}{g:X2}{b:X2}";
        }
    }
}
