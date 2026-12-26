using UnityEngine;

namespace NotePadMod.UI;

internal static class BackgroundRecolor
{
    internal static Sprite Create(Sprite source, Color32 newColor)
    {
        var texture = source.texture;
        var area = source.textureRect;

        var target = RenderTexture.GetTemporary(texture.width, texture.height, 0, RenderTextureFormat.ARGB32);
        var previous = RenderTexture.active;
        Graphics.Blit(texture, target);
        RenderTexture.active = target;

        var copy = new Texture2D((int)area.width, (int)area.height, TextureFormat.RGBA32, false);
        copy.ReadPixels(new Rect(area.x, area.y, area.width, area.height), 0, 0);

        RenderTexture.active = previous;
        RenderTexture.ReleaseTemporary(target);

        var pixels = copy.GetPixels32();
        for (int i = 0; i < pixels.Length; i++)
        {
            var pixel = pixels[i];
            if (pixel.g < 150 || pixel.g - pixel.r < 15 || pixel.g - pixel.b < 15) continue;

            float shade = pixel.g / 223f;
            pixels[i] = new Color32(
                (byte)Mathf.Min(255f, newColor.r * shade),
                (byte)Mathf.Min(255f, newColor.g * shade),
                (byte)Mathf.Min(255f, newColor.b * shade),
                pixel.a);
        }

        copy.SetPixels32(pixels);
        copy.Apply();
        copy.filterMode = texture.filterMode;
        copy.wrapMode = TextureWrapMode.Clamp;
        copy.hideFlags |= HideFlags.HideAndDontSave;

        var pivot = new Vector2(source.pivot.x / source.rect.width, source.pivot.y / source.rect.height);
        var sprite = Sprite.Create(
            copy,
            new Rect(0f, 0f, copy.width, copy.height),
            pivot,
            source.pixelsPerUnit,
            0,
            SpriteMeshType.FullRect,
            source.border);
        sprite.hideFlags |= HideFlags.HideAndDontSave;
        return sprite;
    }
}
