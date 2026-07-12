using UnityEngine;
using UnityEngine.UI;
using System.Collections;

namespace Sitrep.Ui
{
    public class UiAnimator : MonoBehaviour
    {
        private RawImage _scanlineImage;
        private float _scrollSpeed = 0.5f;

        public void Init(RawImage scanlineImage)
        {
            _scanlineImage = scanlineImage;
            if (_scanlineImage != null)
                StartCoroutine(ScrollScanlines());
        }

        public Coroutine FadeIn(Graphic target, float duration)
        {
            return StartCoroutine(FadeCoroutine(target, 0f, 1f, duration));
        }

        public Coroutine FadeOut(Graphic target, float duration)
        {
            return StartCoroutine(FadeCoroutine(target, 1f, 0f, duration));
        }

        private IEnumerator ScrollScanlines()
        {
            var uvRect = _scanlineImage.uvRect;
            while (true)
            {
                uvRect.y += Time.deltaTime * _scrollSpeed;
                _scanlineImage.uvRect = uvRect;
                yield return null;
            }
        }

        private static IEnumerator FadeCoroutine(Graphic target, float from, float to, float duration)
        {
            float t = 0f;
            while (t < duration)
            {
                t += Time.deltaTime;
                float alpha = Mathf.Lerp(from, to, t / duration);
                var c = target.color;
                target.color = new Color(c.r, c.g, c.b, alpha);
                yield return null;
            }
            var final = target.color;
            target.color = new Color(final.r, final.g, final.b, to);
        }
    }
}
