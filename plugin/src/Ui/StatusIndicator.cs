using UnityEngine;
using UnityEngine.UI;
using System.Collections;

namespace Sitrep.Ui
{
    public class StatusIndicator : MonoBehaviour
    {
        private RawImage _dot;
        private RawImage _ring;
        private bool _connected;
        private Coroutine _pulseRoutine;

        private static Texture2D _dotTexture;
        private static Texture2D _ringTexture;

        public void Init(GameObject parent, float x, float y)
        {
            if (_dotTexture == null)
                _dotTexture = TextureFactory.CreateCircleTexture(8);
            if (_ringTexture == null)
                _ringTexture = TextureFactory.CreateCircleTexture(14);

            var ringGo = new GameObject("StatusRing", typeof(RectTransform), typeof(RawImage));
            ringGo.transform.SetParent(parent.transform, false);
            var ringRt = ringGo.GetComponent<RectTransform>();
            ringRt.anchorMin = new Vector2(0, 1);
            ringRt.anchorMax = new Vector2(0, 1);
            ringRt.pivot = new Vector2(0, 1);
            ringRt.sizeDelta = new Vector2(14, 14);
            ringRt.anchoredPosition = new Vector2(x, y);
            _ring = ringGo.GetComponent<RawImage>();
            _ring.texture = _ringTexture;

            var dotGo = new GameObject("StatusDot", typeof(RectTransform), typeof(RawImage));
            dotGo.transform.SetParent(ringGo.transform, false);
            var dotRt = dotGo.GetComponent<RectTransform>();
            dotRt.anchorMin = Vector2.zero;
            dotRt.anchorMax = Vector2.one;
            dotRt.offsetMin = new Vector2(3, 3);
            dotRt.offsetMax = new Vector2(-3, -3);
            _dot = dotGo.GetComponent<RawImage>();
            _dot.texture = _dotTexture;

            SetConnected(true);
        }

        public void SetConnected(bool connected)
        {
            _connected = connected;
            _dot.color = connected ? UiColors.HudGreen : UiColors.HudRed;
            _ring.color = connected ? UiColors.GlowGreen : UiColors.GlowAmber;

            if (_pulseRoutine != null)
                StopCoroutine(_pulseRoutine);
            _pulseRoutine = StartCoroutine(PulseRing());
        }

        private IEnumerator PulseRing()
        {
            var ringRt = _ring.rectTransform;
            var ringColor = _ring.color;

            while (true)
            {
                for (float t = 0; t < 1f; t += Time.deltaTime * 0.5f)
                {
                    float s = Mathf.Lerp(1f, 1.6f, t);
                    ringRt.localScale = new Vector3(s, s, 1);
                    ringColor.a = Mathf.Lerp(0.3f, 0f, t);
                    _ring.color = ringColor;
                    yield return null;
                }
                ringRt.localScale = Vector3.one;
                ringColor.a = 0.3f;
                _ring.color = ringColor;

                yield return new WaitForSeconds(_connected ? 3f : 2f);
            }
        }
    }
}
