using UnityEngine;
using UnityEngine.UI;

namespace TheGodsForgotten
{
    // The full-screen picture object used by both the start screens and the loading screen
    // (adapted from Realms Reforged's StartScreens).
    //
    // It is a uGUI object with three layers: solid black (so nothing behind peeks through), an optional
    // blurred copy of the picture filling the screen (FitWithBlur mode), and the picture itself. A
    // CanvasGroup on top fades the whole thing in and out. It never catches mouse clicks, so the menu
    // buttons in front of it keep working.
    internal static partial class StartScreens
    {
        internal static Background Build(Transform parent, string name)
        {
            var root = new GameObject(name, typeof(RectTransform), typeof(CanvasGroup));
            var rt = (RectTransform)root.transform;
            rt.SetParent(parent, false);
            Stretch(rt);
            var group = root.GetComponent<CanvasGroup>();
            group.blocksRaycasts = false;
            group.interactable = false;

            var blackGo = new GameObject("Black", typeof(RectTransform), typeof(Image));
            blackGo.transform.SetParent(rt, false);
            Stretch((RectTransform)blackGo.transform);
            var black = blackGo.GetComponent<Image>();
            black.color = Color.black;
            black.raycastTarget = false;

            var bgGo = new GameObject("Backdrop", typeof(RectTransform), typeof(RawImage), typeof(AspectRatioFitter));
            bgGo.transform.SetParent(rt, false);
            var bg = bgGo.GetComponent<RawImage>();
            bg.raycastTarget = false;
            var bgFit = bgGo.GetComponent<AspectRatioFitter>();
            bgFit.aspectMode = AspectRatioFitter.AspectMode.EnvelopeParent;

            var picGo = new GameObject("Picture", typeof(RectTransform), typeof(RawImage), typeof(AspectRatioFitter));
            picGo.transform.SetParent(rt, false);
            var pic = picGo.GetComponent<RawImage>();
            pic.raycastTarget = false;

            var b = root.AddComponent<Background>();
            b.Group = group;
            b.Backdrop = bg;
            b.BackdropFit = bgFit;
            b.Picture = pic;
            b.PictureFit = picGo.GetComponent<AspectRatioFitter>();
            group.alpha = 0f;
            b.Show(false, true);
            return b;
        }

        private static void Stretch(RectTransform rt)
        {
            rt.anchorMin = Vector2.zero;
            rt.anchorMax = Vector2.one;
            rt.pivot = new Vector2(0.5f, 0.5f);
            rt.offsetMin = Vector2.zero;
            rt.offsetMax = Vector2.zero;
        }

        internal class Background : MonoBehaviour
        {
            internal CanvasGroup Group;
            internal RawImage Backdrop;
            internal AspectRatioFitter BackdropFit;
            internal RawImage Picture;
            internal AspectRatioFitter PictureFit;

            private Texture2D _tex;
            private Texture2D _blur;
            private string _appliedKey;
            private FitMode _fit = FitMode.Fill;

            internal bool HasPicture { get { return _tex != null; } }

            // Loads and shows a new picture, freeing the previous one (only one is kept in memory).
            internal void SetPicture(StartScreens.Picture p)
            {
                Texture2D tex = p != null ? LoadTexture(p) : null;
                if (tex == null) return;   // keep the old picture if the new one can't be read
                Free();
                _tex = tex;
                _tex.Apply(true, false);
                _appliedKey = null;
                ApplyLayout();
            }

            private void Free()
            {
                if (_tex != null) Destroy(_tex);
                if (_blur != null) Destroy(_blur);
                _tex = null;
                _blur = null;
            }

            private void OnDestroy() { Free(); }

            // Sizes the picture for the current Fit settings. Cheap when nothing changed.
            internal void ApplyLayout()
            {
                if (_tex == null) return;
                FitMode fit = Fit.Value;
                if (fit == FitMode.Auto) fit = _tex.width >= _tex.height * 1.5f ? FitMode.Fill : FitMode.FitWithBlur;
                _fit = fit;
                string key = fit + "|" + Alignment.Value + "|" + ImageSize.Value + "|" + BackdropBrightness.Value;
                if (key == _appliedKey) return;
                _appliedKey = key;

                float aspect = (float)_tex.width / Mathf.Max(1, _tex.height);
                Picture.texture = _tex;
                var prt = Picture.rectTransform;

                bool blur = fit == FitMode.FitWithBlur;
                Backdrop.gameObject.SetActive(blur);
                if (blur)
                {
                    if (_blur == null) _blur = MakeBlur(_tex);
                    float v = BackdropBrightness.Value;
                    Backdrop.texture = _blur;
                    Backdrop.color = new Color(v, v, v, 1f);
                    BackdropFit.aspectRatio = aspect;
                    Stretch(Backdrop.rectTransform);

                    float ax = Alignment.Value == Align.Left ? 0f : Alignment.Value == Align.Right ? 1f : 0.5f;
                    float pad = (1f - ImageSize.Value) / 2f;
                    prt.anchorMin = new Vector2(ax, pad);
                    prt.anchorMax = new Vector2(ax, 1f - pad);
                    prt.pivot = new Vector2(ax, 0.5f);
                    prt.anchoredPosition = Vector2.zero;
                    prt.sizeDelta = Vector2.zero;
                    PictureFit.enabled = true;
                    PictureFit.aspectMode = AspectRatioFitter.AspectMode.HeightControlsWidth;
                    PictureFit.aspectRatio = aspect;
                }
                else if (fit == FitMode.Fill)
                {
                    Stretch(prt);
                    PictureFit.enabled = true;
                    PictureFit.aspectMode = AspectRatioFitter.AspectMode.EnvelopeParent;
                    PictureFit.aspectRatio = aspect;
                }
                else
                {
                    PictureFit.enabled = false;
                    Stretch(prt);
                }
            }

            // Fades towards shown or hidden (instantly when asked, or when FadeSeconds is 0).
            internal void Show(bool on, bool instant)
            {
                if (on) ApplyLayout();
                float target = on && _tex != null ? 1f : 0f;
                float fade = FadeSeconds.Value;
                if (instant || fade <= 0f) SetAlpha(target);
                else SetAlpha(Mathf.MoveTowards(Group.alpha, target, Time.unscaledDeltaTime / fade));
            }

            // Sets how see-through the whole picture is (0 = gone, 1 = solid). Parts are switched off
            // completely while it is invisible, so they cost nothing to draw.
            internal void SetAlpha(float alpha)
            {
                if (alpha > 0f && _tex == null) alpha = 0f;
                Group.alpha = alpha;
                bool visible = Group.alpha > 0.001f;
                for (int i = 0; i < transform.childCount; i++)
                {
                    GameObject child = transform.GetChild(i).gameObject;
                    bool want = visible && (child != Backdrop.gameObject || _fit == FitMode.FitWithBlur);
                    if (child.activeSelf != want) child.SetActive(want);
                }
            }
        }

        // A cheap blur: shrink the picture to about 48 pixels across (averaging), smooth it with a few
        // box passes, and let bilinear filtering spread it back over the whole screen.
        private static Texture2D MakeBlur(Texture2D src)
        {
            int sw = src.width, sh = src.height;
            int w = 48, h = Mathf.Max(8, Mathf.RoundToInt(48f * sh / sw));
            Color32[] p = src.GetPixels32();
            var acc = new Vector3[w * h];
            var cnt = new int[w * h];
            for (int y = 0; y < sh; y++)
            {
                int by = Mathf.Min(h - 1, y * h / sh);
                for (int x = 0; x < sw; x++)
                {
                    int bx = Mathf.Min(w - 1, x * w / sw);
                    Color32 c = p[y * sw + x];
                    int i = by * w + bx;
                    acc[i] += new Vector3(c.r, c.g, c.b);
                    cnt[i]++;
                }
            }
            var cur = new Vector3[w * h];
            for (int i = 0; i < cur.Length; i++) cur[i] = cnt[i] > 0 ? acc[i] / cnt[i] : Vector3.zero;
            for (int pass = 0; pass < 3; pass++)
            {
                var next = new Vector3[w * h];
                for (int y = 0; y < h; y++)
                    for (int x = 0; x < w; x++)
                    {
                        Vector3 sum = Vector3.zero; int n = 0;
                        for (int dy = -1; dy <= 1; dy++)
                            for (int dx = -1; dx <= 1; dx++)
                            {
                                int xx = Mathf.Clamp(x + dx, 0, w - 1), yy = Mathf.Clamp(y + dy, 0, h - 1);
                                sum += cur[yy * w + xx]; n++;
                            }
                        next[y * w + x] = sum / n;
                    }
                cur = next;
            }
            var outPx = new Color32[w * h];
            for (int i = 0; i < outPx.Length; i++)
                outPx[i] = new Color32((byte)cur[i].x, (byte)cur[i].y, (byte)cur[i].z, 255);
            var t = new Texture2D(w, h, TextureFormat.RGBA32, false);
            t.SetPixels32(outPx);
            t.wrapMode = TextureWrapMode.Clamp;
            t.filterMode = FilterMode.Bilinear;
            t.Apply(false, true);
            return t;
        }
    }
}
