using UnityEngine;

namespace Gravity.Client.AppleTree
{
    /// <summary>
    /// 게임 아이콘 Sprite → PNG 또는 JPEG. 아이콘 텍스처가 읽기 불가여도 되게 RenderTexture로 복사해 그 영역만 읽는다.
    /// 분홍(셰이더 깨짐)·빈 그림·너무 작은 그림은 실패로 돌려준다(서버가 '사진 없음 — 이름 표시').
    /// JPEG는 투명이 없으므로 페이지 사진 칸 바탕색(#11161f)에 합성한 뒤 품질 75로 줄인다(PNG의 약 1/9 크기, 12-15 측정).
    /// </summary>
    internal static class IconCapture
    {
        private const int JpegQuality = 75;
        private static readonly Color32 Backdrop = new(17, 22, 31, 255); // 페이지 --surface #11161f

        public static (byte[]? Data, string? Error) Encode(Sprite sprite, string fmt)
        {
            var tex = sprite.texture;
            if (tex == null) return (null, "notexture");
            var r = sprite.textureRect;
            int w = Mathf.RoundToInt(r.width), h = Mathf.RoundToInt(r.height);
            if (w < 8 || h < 8) return (null, "tiny");
            var rt = RenderTexture.GetTemporary(tex.width, tex.height, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
            var prev = RenderTexture.active;
            Texture2D? copy = null;
            try
            {
                Graphics.Blit(tex, rt);
                RenderTexture.active = rt;
                copy = new Texture2D(w, h, TextureFormat.RGBA32, false);
                copy.ReadPixels(new Rect(r.x, r.y, w, h), 0, 0);
                copy.Apply(false);
                RenderTexture.active = prev;

                var px = copy.GetPixels32();
                int n = px.Length, opaque = 0, pink = 0;
                for (int i = 0; i < n; i++)
                {
                    var c = px[i];
                    if (c.a < 16) continue;
                    opaque++;
                    if (c.r > 200 && c.g < 70 && c.b > 200) pink++;
                }
                if (opaque < n / 100 + 1) return (null, "empty");
                if (pink * 4 > opaque) return (null, "pink");

#if SPT5
                Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppStructArray<byte>? bytes;
#else
                byte[]? bytes;
#endif
                if (fmt == "jpg")
                {
                    // 바탕색 위에 그대로(직선 알파) 합성 — 페이지에서 PNG가 같은 바탕 위에 보이는 모습과 같게
                    for (int i = 0; i < n; i++)
                    {
                        var c = px[i];
                        int a = c.a, ia = 255 - a;
                        px[i] = new Color32((byte)((c.r * a + Backdrop.r * ia) / 255), (byte)((c.g * a + Backdrop.g * ia) / 255), (byte)((c.b * a + Backdrop.b * ia) / 255), 255);
                    }
                    copy.SetPixels32(px);
                    copy.Apply(false);
                    bytes = ImageConversion.EncodeToJPG(copy, JpegQuality);
                }
                else bytes = ImageConversion.EncodeToPNG(copy);
                if (bytes == null || bytes.Length == 0) return (null, "encode");
                var managed = new byte[bytes.Length];
                for (int i = 0; i < managed.Length; i++) managed[i] = bytes[i];
                return (managed, null);
            }
            finally
            {
                if (RenderTexture.active == rt) RenderTexture.active = prev;
                RenderTexture.ReleaseTemporary(rt);
                if (copy != null) Object.Destroy(copy);
            }
        }
    }
}
