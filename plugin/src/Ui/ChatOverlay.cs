using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Sitrep.Ui
{
    public class ChatOverlay
    {
        private GameObject _root;
        private GameObject _panel;
        private TextMeshProUGUI _textComponent;
        private ScrollRect _scrollRect;
        private UiAnimator _animator;
        private StatusIndicator _statusIndicator;
        private string _buffer = "";
        private const int MaxLines = 200;

        public void Create()
        {
            _root = new GameObject("SitrepChatCanvas", typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
            var canvas = _root.GetComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 100;
            Object.DontDestroyOnLoad(_root);

            var scaler = _root.GetComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920, 1080);
            scaler.matchWidthOrHeight = 0.5f;

            _panel = new GameObject("Panel", typeof(RectTransform));
            _panel.transform.SetParent(_root.transform, false);
            var panelRt = _panel.GetComponent<RectTransform>();
            panelRt.anchorMin = new Vector2(0, 0);
            panelRt.anchorMax = new Vector2(0.4f, 0.35f);
            panelRt.offsetMin = Vector2.zero;
            panelRt.offsetMax = Vector2.zero;

            var bgGo = new GameObject("PanelBg", typeof(RectTransform), typeof(RawImage));
            bgGo.transform.SetParent(_panel.transform, false);
            var bgRt = bgGo.GetComponent<RectTransform>();
            bgRt.anchorMin = Vector2.zero;
            bgRt.anchorMax = Vector2.one;
            bgRt.offsetMin = Vector2.zero;
            bgRt.offsetMax = Vector2.zero;
            var bgImage = bgGo.GetComponent<RawImage>();
            bgImage.texture = TextureFactory.CreateFrostedGlassTexture(8, 8);
            bgImage.color = Color.white;

            var slGo = new GameObject("Scanlines", typeof(RectTransform), typeof(RawImage));
            slGo.transform.SetParent(_panel.transform, false);
            var slRt = slGo.GetComponent<RectTransform>();
            slRt.anchorMin = Vector2.zero;
            slRt.anchorMax = Vector2.one;
            slRt.offsetMin = Vector2.zero;
            slRt.offsetMax = Vector2.zero;
            var slImage = slGo.GetComponent<RawImage>();
            slImage.texture = TextureFactory.CreateScanlineTexture(4, 6, 2f, 4f);
            slImage.color = Color.white;

            var scrollGo = new GameObject("ScrollRect", typeof(RectTransform), typeof(ScrollRect));
            scrollGo.transform.SetParent(_panel.transform, false);
            var scrollRt = scrollGo.GetComponent<RectTransform>();
            scrollRt.anchorMin = Vector2.zero;
            scrollRt.anchorMax = Vector2.one;
            scrollRt.offsetMin = new Vector2(10, 10);
            scrollRt.offsetMax = new Vector2(-10, -10);

            var viewportGo = new GameObject("Viewport", typeof(RectTransform), typeof(RectMask2D), typeof(Image));
            viewportGo.transform.SetParent(scrollGo.transform, false);
            var vpRt = viewportGo.GetComponent<RectTransform>();
            vpRt.anchorMin = Vector2.zero;
            vpRt.anchorMax = Vector2.one;
            vpRt.offsetMin = Vector2.zero;
            vpRt.offsetMax = Vector2.zero;
            var vpImage = viewportGo.GetComponent<Image>();
            vpImage.color = Color.clear;
            vpImage.raycastTarget = true;

            var contentGo = new GameObject("Content", typeof(RectTransform));
            contentGo.transform.SetParent(viewportGo.transform, false);
            var contentRt = contentGo.GetComponent<RectTransform>();
            contentRt.anchorMin = new Vector2(0, 1);
            contentRt.anchorMax = new Vector2(1, 1);
            contentRt.pivot = new Vector2(0, 1);
            contentRt.sizeDelta = new Vector2(0, 0);

            var textGo = new GameObject("ChatText", typeof(RectTransform), typeof(TextMeshProUGUI));
            textGo.transform.SetParent(contentGo.transform, false);
            _textComponent = textGo.GetComponent<TextMeshProUGUI>();
            _textComponent.font = FontLoader.GetDefaultFont();
            _textComponent.fontSize = 13;
            _textComponent.color = UiColors.TextPrimary;
            _textComponent.alignment = TextAlignmentOptions.BottomLeft;
            _textComponent.enableWordWrapping = true;
            _textComponent.overflowMode = TextOverflowModes.Truncate;
            _textComponent.raycastTarget = false;

            _scrollRect = scrollGo.GetComponent<ScrollRect>();
            _scrollRect.content = contentRt;
            _scrollRect.viewport = viewportGo.GetComponent<RectTransform>();
            _scrollRect.vertical = true;
            _scrollRect.movementType = ScrollRect.MovementType.Clamped;

            _animator = _panel.AddComponent<UiAnimator>();
            _animator.Init(slImage);

            _animator.FadeIn(bgImage, 0.5f);
            _animator.FadeIn(slImage, 0.6f);

            var statusGo = new GameObject("StatusIndicator", typeof(RectTransform));
            statusGo.transform.SetParent(_panel.transform, false);
            _statusIndicator = statusGo.AddComponent<StatusIndicator>();
            _statusIndicator.Init(statusGo, -30, -10);
        }

        public void AppendMessage(string player, string message, string voice)
        {
            var timestamp = System.DateTime.Now.ToString("HH:mm:ss");
            var line = $"<color=#{UiColors.HudGreen.ToHex()}>[{timestamp}]</color> <color=#{UiColors.HudGreenDim.ToHex()}>{player}</color> {message}";
            _buffer = _buffer + "\n" + line;

            var lines = _buffer.Split('\n');
            if (lines.Length > MaxLines)
                _buffer = string.Join("\n", lines, lines.Length - MaxLines, MaxLines);

            _textComponent.text = _buffer;

            Canvas.ForceUpdateCanvases();
            _scrollRect.verticalNormalizedPosition = 0f;
        }

        public void Destroy()
        {
            if (_root != null)
                Object.Destroy(_root);
        }

        public void SetConnectionStatus(bool connected)
        {
            if (_statusIndicator != null)
                _statusIndicator.SetConnected(connected);
        }

        public void SetVisible(bool visible)
        {
            if (_panel != null)
                _panel.SetActive(visible);
        }

        public bool ContainsMouse(Vector2 screenPoint)
        {
            if (_panel == null) return false;
            var panelRt = _panel.GetComponent<RectTransform>();
            return RectTransformUtility.RectangleContainsScreenPoint(panelRt, screenPoint, null);
        }
    }
}
