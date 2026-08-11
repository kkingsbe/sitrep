using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Sitrep.Ui
{
    /// <summary>
    /// Reusable programmatic uGUI control builders for the SITREP comms console.
    /// All controls use the cockpit palette from UiColors and the shared TMP font.
    /// </summary>
    internal static class UiFactory
    {
        // ---------- basic pieces ----------

        public static RectTransform Rect(GameObject go)
        {
            return go.GetComponent<RectTransform>();
        }

        public static GameObject CreateObject(string name, Transform parent, params System.Type[] components)
        {
            var go = new GameObject(name, typeof(RectTransform));
            foreach (var c in components)
                go.AddComponent(c);
            // Zero the rect explicitly: a fresh RectTransform can carry a nonzero
            // default sizeDelta, which silently inflates anchored layouts.
            var rt = go.GetComponent<RectTransform>();
            rt.sizeDelta = Vector2.zero;
            rt.anchoredPosition = Vector2.zero;
            go.transform.SetParent(parent, false);
            return go;
        }

        /// <summary>Anchors a rect to fill its parent with the given insets.</summary>
        public static RectTransform Fill(GameObject go, float left, float bottom, float right, float top)
        {
            var rt = Rect(go);
            rt.anchorMin = Vector2.zero;
            rt.anchorMax = Vector2.one;
            rt.offsetMin = new Vector2(left, bottom);
            rt.offsetMax = new Vector2(-right, -top);
            return rt;
        }

        /// <summary>
        /// Panel with a fixed-width frame. Uses a 9-slice sprite
        /// (Image.Type.Sliced, PPU = 1) so the border is exactly borderPx
        /// canvas units at any panel size — a stretched RawImage frame grows
        /// with the rect and can overrun the content padding.
        /// </summary>
        public static Image CreatePanel(Transform parent, string name, Color bgColor, Color borderColor, int borderPx = 1)
        {
            var go = CreateObject(name, parent, typeof(Image));
            var img = go.GetComponent<Image>();
            img.sprite = TextureFactory.CreateFramedSprite(bgColor, borderColor, borderPx);
            img.type = Image.Type.Sliced;
            img.pixelsPerUnitMultiplier = TextureFactory.FramedPpuMultiplier;
            img.color = Color.white;
            return img;
        }

        public static Image CreateBar(Transform parent, string name, Color color, bool raycast = false)
        {
            var go = CreateObject(name, parent, typeof(Image));
            var img = go.GetComponent<Image>();
            img.color = color;
            img.raycastTarget = raycast;
            return img;
        }

        public static TextMeshProUGUI CreateLabel(Transform parent, string name, string text,
            int fontSize, Color color,
            TextAlignmentOptions align = TextAlignmentOptions.Left,
            FontStyles style = FontStyles.Normal)
        {
            var go = CreateObject(name, parent, typeof(TextMeshProUGUI));
            var tmp = go.GetComponent<TextMeshProUGUI>();
            tmp.font = FontLoader.GetDefaultFont();
            tmp.fontSize = fontSize;
            tmp.fontStyle = style;
            tmp.color = color;
            tmp.text = text;
            tmp.alignment = align;
            tmp.raycastTarget = false;
            return tmp;
        }

        // ---------- buttons ----------

        public static Button CreateButton(Transform parent, string name, string label,
            System.Action onClick, int fontSize = 12, bool bold = false,
            Color? bgColor = null, Color? textColor = null)
        {
            var go = CreateObject(name, parent, typeof(Image), typeof(Button));
            var img = go.GetComponent<Image>();
            img.color = Color.white; // actual colors come from the Button ColorBlock

            var btn = go.GetComponent<Button>();
            btn.targetGraphic = img;
            var cb = btn.colors;
            cb.normalColor = bgColor ?? UiColors.BgPanelRaised;
            cb.highlightedColor = UiColors.HoverBg;
            cb.pressedColor = UiColors.HudGreenDim;
            cb.selectedColor = bgColor ?? UiColors.BgPanelRaised;
            cb.disabledColor = UiColors.BgInset;
            cb.colorMultiplier = 1f;
            cb.fadeDuration = 0.08f;
            btn.colors = cb;

            if (onClick != null)
                btn.onClick.AddListener(new UnityEngine.Events.UnityAction(onClick));

            var tmp = CreateLabel(go.transform, "Text", label, fontSize,
                textColor ?? UiColors.TextPrimary, TextAlignmentOptions.Center,
                bold ? FontStyles.Bold : FontStyles.Normal);
            Fill(tmp.gameObject, 4, 0, 4, 0);
            tmp.raycastTarget = false;
            tmp.enableWordWrapping = false;
            tmp.overflowMode = TextOverflowModes.Ellipsis;

            return btn;
        }

        // ---------- toggle ----------

        public static Toggle CreateToggleRow(Transform parent, string name, string label,
            bool initial, UnityEngine.Events.UnityAction<bool> onChanged, float boxSize = 18f)
        {
            var go = CreateObject(name, parent, typeof(Toggle));
            var toggle = go.GetComponent<Toggle>();
            // SetIsOnWithoutNotify: plain isOn assignment fires onValueChanged when the
            // persisted value is true, which used to mark the config dirty on panel open.
            toggle.SetIsOnWithoutNotify(initial);
            if (onChanged != null)
                toggle.onValueChanged.AddListener(onChanged);

            var boxGo = CreateObject("Box", go.transform, typeof(Image));
            var boxRt = Rect(boxGo);
            boxRt.anchorMin = new Vector2(0, 0.5f);
            boxRt.anchorMax = new Vector2(0, 0.5f);
            boxRt.pivot = new Vector2(0, 0.5f);
            boxRt.sizeDelta = new Vector2(boxSize, boxSize);
            boxRt.anchoredPosition = Vector2.zero;
            var boxImg = boxGo.GetComponent<Image>();
            // bordered box: a flat dark square is nearly invisible when unchecked;
            // sliced sprite keeps the frame at a constant 2 units on the small box
            boxImg.sprite = TextureFactory.CreateFramedSprite(UiColors.BgInset, UiColors.HudGreenDim, 2);
            boxImg.type = Image.Type.Sliced;
            boxImg.pixelsPerUnitMultiplier = TextureFactory.FramedPpuMultiplier;
            boxImg.color = Color.white;
            toggle.targetGraphic = boxImg;
            var cb = toggle.colors;
            cb.normalColor = Color.white;
            cb.highlightedColor = new Color(0.8f, 1f, 0.9f);
            cb.pressedColor = new Color(0.6f, 0.9f, 0.75f);
            cb.fadeDuration = 0.08f;
            toggle.colors = cb;

            var checkGo = CreateObject("Checkmark", boxGo.transform, typeof(Image));
            var checkRt = Rect(checkGo);
            checkRt.anchorMin = Vector2.zero;
            checkRt.anchorMax = Vector2.one;
            checkRt.offsetMin = new Vector2(3, 3);
            checkRt.offsetMax = new Vector2(-3, -3);
            var checkImg = checkGo.GetComponent<Image>();
            checkImg.color = UiColors.HudGreen;
            checkImg.raycastTarget = false;
            toggle.graphic = checkImg;

            var tmp = CreateLabel(go.transform, "Text", label, 12, UiColors.TextPrimary,
                TextAlignmentOptions.Left, FontStyles.Normal);
            var labelRt = Rect(tmp.gameObject);
            labelRt.anchorMin = Vector2.zero;
            labelRt.anchorMax = Vector2.one;
            labelRt.offsetMin = new Vector2(boxSize + 10, 0);
            labelRt.offsetMax = Vector2.zero;
            // keep raycast enabled so label clicks bubble up to the Toggle
            tmp.raycastTarget = true;

            return toggle;
        }

        // ---------- slider (with caption + live value label) ----------

        public class SliderRow
        {
            public Slider Slider;
            public TextMeshProUGUI ValueLabel;

            public void SetValue(float v, bool notify = true)
            {
                if (notify) Slider.value = v;
                else Slider.SetValueWithoutNotify(v);
                UpdateLabel(v);
            }

            public void UpdateLabel(float v)
            {
                if (ValueLabel != null)
                    ValueLabel.text = Format(v);
            }

            public System.Func<float, string> Format = f => f.ToString("0.00");
        }

        public static SliderRow CreateSliderRow(Transform parent, string name, string caption,
            float min, float max, float initial,
            UnityEngine.Events.UnityAction<float> onChanged,
            System.Func<float, string> format = null,
            float? resetValue = null)
        {
            var row = new SliderRow();
            if (format != null) row.Format = format;

            var root = CreateObject(name, parent);
            var vlg = root.AddComponent<VerticalLayoutGroup>();
            vlg.spacing = 2;
            vlg.childForceExpandWidth = true;
            vlg.childForceExpandHeight = false;
            vlg.childControlWidth = true;
            vlg.childControlHeight = true;

            // caption row: caption left, value right
            var capGo = CreateObject("Caption", root.transform);
            var capLe = capGo.AddComponent<LayoutElement>();
            capLe.preferredHeight = 16;
            var capTmp = CreateLabel(capGo.transform, "CaptionText", caption.ToUpperInvariant(), 10,
                UiColors.TextSecondary, TextAlignmentOptions.Left,
                FontStyles.Bold);
            var capRt = Rect(capTmp.gameObject);
            capRt.anchorMin = Vector2.zero;
            capRt.anchorMax = new Vector2(1, 1);
            capRt.offsetMin = Vector2.zero;
            capRt.offsetMax = new Vector2(resetValue.HasValue ? -92 : -54, 0);

            var valTmp = CreateLabel(capGo.transform, "Value", "", 11,
                UiColors.HudGreen, TextAlignmentOptions.Right, FontStyles.Bold);
            var valRt = Rect(valTmp.gameObject);
            valRt.anchorMin = new Vector2(1, 0);
            valRt.anchorMax = Vector2.one;
            valRt.offsetMin = new Vector2(resetValue.HasValue ? -92 : -54, 0);
            valRt.offsetMax = new Vector2(resetValue.HasValue ? -44 : 0, 0);
            row.ValueLabel = valTmp;

            if (resetValue.HasValue)
            {
                var reset = CreateButton(capGo.transform, "Reset", "RESET",
                    () => row.SetValue(resetValue.Value), fontSize: 7, bold: true,
                    bgColor: Color.clear, textColor: UiColors.TextMuted);
                var resetRt = Rect(reset.gameObject);
                resetRt.anchorMin = new Vector2(1, 0);
                resetRt.anchorMax = Vector2.one;
                resetRt.pivot = new Vector2(1, 0.5f);
                resetRt.sizeDelta = new Vector2(40, 0);
                resetRt.anchoredPosition = Vector2.zero;
            }

            // slider
            var sliderGo = CreateObject("Slider", root.transform, typeof(Slider));
            var sliderLe = sliderGo.AddComponent<LayoutElement>();
            sliderLe.preferredHeight = 14;
            var slider = sliderGo.GetComponent<Slider>();
            slider.minValue = min;
            slider.maxValue = max;
            slider.wholeNumbers = false;

            var bgGo = CreateObject("Background", sliderGo.transform, typeof(Image));
            var bgRt = Rect(bgGo);
            bgRt.anchorMin = new Vector2(0, 0.5f);
            bgRt.anchorMax = new Vector2(1, 0.5f);
            bgRt.sizeDelta = new Vector2(0, 4);
            bgRt.anchoredPosition = Vector2.zero;
            bgGo.GetComponent<Image>().color = UiColors.BorderSubtle;

            var fillAreaGo = CreateObject("Fill Area", sliderGo.transform);
            var faRt = Rect(fillAreaGo);
            faRt.anchorMin = Vector2.zero;
            faRt.anchorMax = Vector2.one;
            faRt.offsetMin = new Vector2(0, 5);
            faRt.offsetMax = new Vector2(0, -5);

            var fillGo = CreateObject("Fill", fillAreaGo.transform, typeof(Image));
            var fillRt = Rect(fillGo);
            fillRt.anchorMin = Vector2.zero;
            fillRt.anchorMax = Vector2.one;
            fillRt.offsetMin = Vector2.zero;
            fillRt.offsetMax = Vector2.zero;
            fillGo.GetComponent<Image>().color = UiColors.HudGreen;
            fillGo.GetComponent<Image>().raycastTarget = false;
            slider.fillRect = fillRt;

            var handleAreaGo = CreateObject("Handle Slide Area", sliderGo.transform);
            var haRt = Rect(handleAreaGo);
            haRt.anchorMin = Vector2.zero;
            haRt.anchorMax = Vector2.one;
            haRt.offsetMin = new Vector2(7, 0);
            haRt.offsetMax = new Vector2(-7, 0);

            var handleGo = CreateObject("Handle", handleAreaGo.transform, typeof(Image));
            var handleRt = Rect(handleGo);
            handleRt.sizeDelta = new Vector2(12, 14);
            var handleImg = handleGo.GetComponent<Image>();
            handleImg.color = UiColors.HudGreen;
            slider.handleRect = handleRt;
            slider.direction = Slider.Direction.LeftToRight;
            slider.targetGraphic = handleImg;
            var scb = slider.colors;
            scb.normalColor = UiColors.HudGreen;
            scb.highlightedColor = Color.white;
            scb.pressedColor = UiColors.HudGreenDim;
            scb.fadeDuration = 0.08f;
            slider.colors = scb;

            row.Slider = slider;
            slider.onValueChanged.AddListener(new UnityEngine.Events.UnityAction<float>(v =>
            {
                row.UpdateLabel(v);
                onChanged?.Invoke(v);
            }));
            row.SetValue(initial, false);

            return row;
        }

        // ---------- compact two-option segmented control ----------

        public sealed class SegmentedControl
        {
            public Button FirstButton;
            public Button SecondButton;
            public TextMeshProUGUI FirstLabel;
            public TextMeshProUGUI SecondLabel;
            public Image FirstBackground;
            public Image SecondBackground;

            public void SetFirstSelected(bool firstSelected)
            {
                Apply(FirstBackground, FirstLabel, firstSelected);
                Apply(SecondBackground, SecondLabel, !firstSelected);
            }

            private static void Apply(Image background, TextMeshProUGUI label, bool selected)
            {
                background.sprite = TextureFactory.CreateFramedSprite(
                    selected ? UiColors.SelectionBg : UiColors.BgInset,
                    selected ? UiColors.HudGreenDim : UiColors.BorderSubtle, 1);
                background.type = Image.Type.Sliced;
                background.pixelsPerUnitMultiplier = TextureFactory.FramedPpuMultiplier;
                background.color = Color.white;
                label.color = selected ? UiColors.HudGreen : UiColors.TextSecondary;
            }
        }

        public static SegmentedControl CreateSegmentedControl(Transform parent, string name,
            string firstText, string secondText, System.Action<bool> onSelectionChanged)
        {
            var root = CreateObject(name, parent);
            var layout = root.AddComponent<HorizontalLayoutGroup>();
            layout.spacing = 2;
            layout.childForceExpandWidth = true;
            layout.childForceExpandHeight = true;
            layout.childControlWidth = true;
            layout.childControlHeight = true;

            var result = new SegmentedControl();
            result.FirstButton = CreateButton(root.transform, "First", firstText,
                () =>
                {
                    result.SetFirstSelected(true);
                    onSelectionChanged?.Invoke(true);
                }, fontSize: 8, bold: true, bgColor: UiColors.BgInset,
                textColor: UiColors.TextSecondary);
            result.SecondButton = CreateButton(root.transform, "Second", secondText,
                () =>
                {
                    result.SetFirstSelected(false);
                    onSelectionChanged?.Invoke(false);
                }, fontSize: 8, bold: true, bgColor: UiColors.BgInset,
                textColor: UiColors.TextSecondary);
            result.FirstButton.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;
            result.SecondButton.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;
            result.FirstBackground = result.FirstButton.GetComponent<Image>();
            result.SecondBackground = result.SecondButton.GetComponent<Image>();
            result.FirstLabel = result.FirstButton.GetComponentInChildren<TextMeshProUGUI>();
            result.SecondLabel = result.SecondButton.GetComponentInChildren<TextMeshProUGUI>();
            return result;
        }

        // ---------- input field ----------

        public static TMP_InputField CreateInputField(Transform parent, string name,
            string placeholderText, UnityEngine.Events.UnityAction<string> onChanged)
        {
            var go = CreateObject(name, parent, typeof(Image), typeof(TMP_InputField));
            var bg = go.GetComponent<Image>();
            // Visible bezel so the field reads as editable, not as a plain readout;
            // sliced sprite keeps the frame at 2 canvas units regardless of field size
            bg.sprite = TextureFactory.CreateFramedSprite(UiColors.BgInset, UiColors.BorderPanel);
            bg.type = Image.Type.Sliced;
            bg.pixelsPerUnitMultiplier = TextureFactory.FramedPpuMultiplier;
            bg.color = Color.white;

            var textAreaGo = CreateObject("Text Area", go.transform, typeof(RectMask2D));
            var textAreaRt = Rect(textAreaGo);
            textAreaRt.anchorMin = Vector2.zero;
            textAreaRt.anchorMax = Vector2.one;
            textAreaRt.offsetMin = new Vector2(8, 2);
            textAreaRt.offsetMax = new Vector2(-8, -2);

            var placeholderTmp = CreateLabel(textAreaGo.transform, "Placeholder", placeholderText,
                11, UiColors.TextMuted, TextAlignmentOptions.Left, FontStyles.Italic);
            Fill(placeholderTmp.gameObject, 0, 0, 0, 0);

            var textTmp = CreateLabel(textAreaGo.transform, "Text", "", 11,
                UiColors.TextPrimary, TextAlignmentOptions.Left);
            textTmp.richText = false;
            Fill(textTmp.gameObject, 0, 0, 0, 0);

            var input = go.GetComponent<TMP_InputField>();
            input.textViewport = textAreaRt;
            input.textComponent = textTmp;
            input.placeholder = placeholderTmp;
            input.caretColor = UiColors.HudGreen;
            input.selectionColor = new Color(UiColors.HudGreen.r, UiColors.HudGreen.g, UiColors.HudGreen.b, 0.35f);
            if (onChanged != null)
                input.onValueChanged.AddListener(onChanged);
            return input;
        }

        // ---------- scroll view ----------

        /// <summary>
        /// Creates a vertical ScrollRect with a RectMask2D viewport. The content rect
        /// gets a VerticalLayoutGroup + ContentSizeFitter so children stack top-down.
        /// When addScrollbar is true, a thin auto-hiding scrollbar is docked on the
        /// right edge and the viewport is inset so rows never slide underneath it.
        /// </summary>
        public static ScrollRect CreateScrollView(Transform parent, string name,
            out RectTransform content, float spacing = 2f, RectOffset padding = null,
            bool addScrollbar = false)
        {
            var scrollGo = CreateObject(name, parent, typeof(ScrollRect));
            var viewportGo = CreateObject("Viewport", scrollGo.transform, typeof(RectMask2D), typeof(Image));
            Fill(viewportGo, 0, 0, 0, 0);
            viewportGo.GetComponent<RectMask2D>().padding = Vector4.zero;
            var vpImage = viewportGo.GetComponent<Image>();
            vpImage.color = Color.clear;
            vpImage.raycastTarget = true;

            var contentGo = CreateObject("Content", viewportGo.transform);
            content = Rect(contentGo);
            content.anchorMin = new Vector2(0, 1);
            content.anchorMax = new Vector2(1, 1);
            content.pivot = new Vector2(0.5f, 1);
            content.anchoredPosition = Vector2.zero;
            content.sizeDelta = Vector2.zero; // width must match the viewport exactly

            var vlg = contentGo.AddComponent<VerticalLayoutGroup>();
            vlg.spacing = spacing;
            vlg.padding = padding ?? new RectOffset(4, 4, 4, 4);
            vlg.childAlignment = TextAnchor.UpperLeft;
            vlg.childForceExpandWidth = true;
            vlg.childForceExpandHeight = false;
            vlg.childControlWidth = true;
            vlg.childControlHeight = true;

            var csf = contentGo.AddComponent<ContentSizeFitter>();
            csf.verticalFit = ContentSizeFitter.FitMode.PreferredSize;

            var scroll = scrollGo.GetComponent<ScrollRect>();
            scroll.content = content;
            scroll.viewport = Rect(viewportGo);
            scroll.horizontal = false;
            scroll.vertical = true;
            scroll.movementType = ScrollRect.MovementType.Clamped;
            scroll.scrollSensitivity = 20f;

            if (addScrollbar)
            {
                var sbGo = CreateObject("Scrollbar", scrollGo.transform, typeof(Image), typeof(Scrollbar));
                var sbRt = Rect(sbGo);
                sbRt.anchorMin = new Vector2(1, 0);
                sbRt.anchorMax = new Vector2(1, 1);
                sbRt.pivot = new Vector2(1, 0.5f);
                sbRt.sizeDelta = new Vector2(6, 0);
                sbRt.anchoredPosition = Vector2.zero;
                sbGo.GetComponent<Image>().color = UiColors.BgInset;

                var handleGo = CreateObject("Handle", sbGo.transform, typeof(Image));
                var handleRt = Rect(handleGo);
                handleRt.anchorMin = Vector2.zero;
                handleRt.anchorMax = Vector2.one;
                handleRt.pivot = new Vector2(0.5f, 0f);
                handleRt.sizeDelta = new Vector2(0, 24);
                handleRt.anchoredPosition = Vector2.zero;
                var handleImg = handleGo.GetComponent<Image>();
                handleImg.color = UiColors.BorderPanel;

                var sb = sbGo.GetComponent<Scrollbar>();
                sb.handleRect = handleRt;
                sb.targetGraphic = handleImg;
                sb.direction = Scrollbar.Direction.BottomToTop;
                var scb = sb.colors;
                scb.normalColor = UiColors.BorderPanel;
                scb.highlightedColor = UiColors.HudGreenDim;
                scb.pressedColor = UiColors.HudGreen;
                scb.fadeDuration = 0.08f;
                sb.colors = scb;

                scroll.verticalScrollbar = sb;
                scroll.verticalScrollbarVisibility = ScrollRect.ScrollbarVisibility.AutoHide;

                // inset the viewport so content never renders under the bar
                Rect(viewportGo).offsetMax = new Vector2(-8f, 0f);
            }

            return scroll;
        }
    }
}
