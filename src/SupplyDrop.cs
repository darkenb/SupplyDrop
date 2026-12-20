using System;
using System.Globalization;
using System.Reflection;
using BepInEx;
using BepInEx.Configuration;
using HarmonyLib;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using Object = UnityEngine.Object;

[assembly: AssemblyVersion("1.0.3.0")]
[assembly: AssemblyFileVersion("1.0.3.0")]
[assembly: AssemblyInformationalVersion("1.0.3")]

namespace SupplyDrop
{
    public static class Amount
    {
        public const int Max = 999999999;  // nine digits: the field's character limit

        // 0 when the text is not a whole number of at least 1.
        public static int Parse(string text) =>
            int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out int n) && n > 0 ? Math.Min(n, Max) : 0;

        public static string Format(long n) => n.ToString("N0", CultureInfo.InvariantCulture);
    }

    [BepInPlugin("bug.dsp.supplydrop", "SupplyDrop", "1.0.3")]
    public partial class Plugin : BaseUnityPlugin
    {
        const int SandId = 1099;  // soil pile: the game keeps it as a counter, not an inventory item
        const float Width = 340f, Height = 292f, Left = 20f, Inner = Width - 2 * Left;
        static readonly int[] Presets = { 1, 10, 100, 1000 };
        // Tokens from the game's own window, as in PocketCalc. Palette order: rest, hover, pressed, text.
        static readonly Color Ink = new Color32(232, 246, 252, 255), Soft = new Color32(176, 208, 220, 255), Accent = new Color32(253, 150, 94, 255), AccentInk = new Color32(28, 14, 6, 255), Scrim = new Color32(4, 22, 30, 168), Well = new Color32(0, 10, 16, 120), Bad = new Color32(255, 150, 130, 255);
        static readonly Color[] Glass = { new Color32(167, 233, 255, 56), new Color32(167, 233, 255, 92), new Color32(167, 233, 255, 32), Ink };
        static readonly Color[] Give_ = { Accent, new Color32(255, 174, 128, 255), new Color32(226, 128, 76, 255), AccentInk };
        static ConfigEntry<KeyboardShortcut> hotkey;
        static GameObject win;
        static RectTransform root;
        static Image icon;
        static Text nameText, infoText, statusText;
        static InputField amountField;
        static ItemProto selected;
        static Player lastPlayer;
        static int lastShownId = int.MinValue;
        static long lastShownCount = long.MinValue;
        static readonly Vector3[] cornerBufA = new Vector3[4], cornerBufB = new Vector3[4];
        static readonly Action<ItemProto> OnPicked = p => { if (p != null) Select(p); };
        Harmony harmony;

        public static bool Open => win != null && win.activeInHierarchy;

        void Awake()
        {
            hotkey = Config.Bind("General", "Hotkey", new KeyboardShortcut(KeyCode.G, KeyCode.LeftControl, KeyCode.LeftShift), "Opens and closes the SupplyDrop window.");
            harmony = new Harmony("bug.dsp.supplydrop");
            harmony.PatchAll(typeof(Patches));
        }

        void OnDestroy()
        {
            RestorePicker();
            if (harmony != null)
            {
                try { harmony.UnpatchSelf(); } catch (Exception) { }
                harmony = null;
            }
            if (win != null) { Object.Destroy(win); win = null; }
            root = null;
            icon = null;
            nameText = infoText = statusText = null;
            amountField = null;
            selected = null;
            lastPlayer = null;
            lastShownId = int.MinValue;
            lastShownCount = long.MinValue;
        }

        static void ClearSelection()
        {
            selected = null;
            lastShownId = int.MinValue;
            lastShownCount = long.MinValue;
            if (icon != null) { icon.sprite = null; icon.enabled = false; }
            if (nameText != null) nameText.text = "No item";
            if (statusText != null) statusText.text = "";
        }

        void Update()
        {
            // Paused means the Esc menu; the game UI is closed on the main menu and while loading.
            var uiGame = UIRoot.instance?.uiGame;
            Player player = GameMain.mainPlayer;
            if (!ReferenceEquals(player, lastPlayer))
            {
                lastPlayer = player;
                ClearSelection();
            }
            if (!GameMain.isRunning || DSPGame.IsMenuDemo || GameMain.isPaused || uiGame == null || !uiGame.active || player == null)
            {
                if (Open) Hide();
                return;
            }
            var focused = EventSystem.current == null ? null : EventSystem.current.currentSelectedGameObject;
            bool typingElsewhere = focused != null && focused.GetComponent<InputField>() != null && focused != amountField?.gameObject;
            if (!typingElsewhere && hotkey.Value.IsDown())
            {
                if (Open) Hide();
                else Show();
            }
            if (Open)
            {
                if (focused == amountField?.gameObject && (Input.GetKeyDown(KeyCode.Return) || Input.GetKeyDown(KeyCode.KeypadEnter)))
                    Give();
                ShowState();
            }
        }

        static void Show()
        {
            if (win == null) Build();
            if (win == null) return;
            win.SetActive(true);
            win.transform.SetAsLastSibling();
            ClampToScreen(root);
            statusText.text = "";
            lastShownId = int.MinValue;
            lastShownCount = long.MinValue;
            if (selected == null) Pick();
        }

        public static void Hide()
        {
            if (win != null) win.SetActive(false);
            var picker = UIRoot.instance?.uiGame?.itemPicker;
            if (UIItemPicker.isOpened && picker != null && picker.onReturn == OnPicked) UIItemPicker.Close();  // only our own picker
        }

        public static Vector2 ClampDelta(Vector2 min, Vector2 max, Rect area, float margin = 8f)
        {
            if (area.width <= margin * 2f || area.height <= margin * 2f) return Vector2.zero;
            float dx = 0f, dy = 0f;
            float left = area.xMin + margin, right = area.xMax - margin;
            float bottom = area.yMin + margin, top = area.yMax - margin;
            if (max.x > right) dx += right - max.x;
            if (min.x + dx < left) dx += left - (min.x + dx);
            if (min.y < bottom) dy += bottom - min.y;
            if (max.y + dy > top) dy += top - (max.y + dy);  // keep title/top visible if taller than screen
            return new Vector2(dx, dy);
        }

        public static Vector2 ClampDelta(Vector2 min, Vector2 max, float screenW, float screenH, float margin = 8f) =>
            ClampDelta(min, max, new Rect(0f, 0f, screenW, screenH), margin);

        static void GetBoundsIn(RectTransform space, RectTransform rt, Vector3[] buf, out Vector2 min, out Vector2 max)
        {
            rt.GetWorldCorners(buf);
            Vector2 p0 = space.InverseTransformPoint(buf[0]);
            min = max = p0;
            for (int i = 1; i < 4; i++)
            {
                Vector2 p = space.InverseTransformPoint(buf[i]);
                if (p.x < min.x) min.x = p.x;
                if (p.x > max.x) max.x = p.x;
                if (p.y < min.y) min.y = p.y;
                if (p.y > max.y) max.y = p.y;
            }
        }

        // Clamp in the rootCanvas's local plane: DSP's UI canvas uses a perspective ScreenSpaceCamera, so GetWorldCorners()
        // returns world-space coordinates rather than pixel coordinates (comparing against Screen.width would push windows off-screen).
        static void ClampToScreen(RectTransform rt)
        {
            if (rt == null) return;
            var screen = rt.GetComponentInParent<Canvas>()?.rootCanvas?.transform as RectTransform;
            if (screen == null) return;
            GetBoundsIn(screen, rt, cornerBufA, out Vector2 min, out Vector2 max);
            Vector2 delta = ClampDelta(min, max, screen.rect);
            if (delta != Vector2.zero) rt.position += screen.TransformVector(delta);
            Vector3 local = rt.localPosition;
            if (local.z != 0f) rt.localPosition = new Vector3(local.x, local.y, 0f);
        }

        static void Pick()
        {
            if (UIItemPicker.isOpened || root == null) return;
            UIItemPicker.showAll = false;  // only what research has unlocked so far
            UIItemPicker.Popup(root.anchoredPosition, OnPicked);
            if (!UIItemPicker.isOpened) return;
            var picker = UIRoot.instance?.uiGame?.itemPicker?.pickerTrans;
            if (picker == null) return;
            WrapTabs(UIRoot.instance.uiGame.itemPicker);
            // Line up by the real rectangles in canvas space: CommonAPI widens the picker for its extra tabs, so its size is not fixed.
            var screen = picker.GetComponentInParent<Canvas>()?.rootCanvas?.transform as RectTransform;
            if (screen != null)
            {
                GetBoundsIn(screen, picker, cornerBufA, out Vector2 pMin, out Vector2 pMax);
                GetBoundsIn(screen, root, cornerBufB, out Vector2 wMin, out Vector2 wMax);
                const float gap = 10f;
                float pWidth = pMax.x - pMin.x;
                float targetLeft = wMin.x - gap - pWidth;
                if (targetLeft < screen.rect.xMin + 8f && wMax.x + gap + pWidth <= screen.rect.xMax - 8f)
                    targetLeft = wMax.x + gap;
                Vector2 shift = new Vector2(targetLeft - pMin.x, wMax.y - pMax.y);
                if (shift != Vector2.zero) picker.position += screen.TransformVector(shift);
            }
            else
            {
                picker.GetWorldCorners(cornerBufA);
                root.GetWorldCorners(cornerBufB);
                float gap = 10f * root.lossyScale.x;
                picker.position += new Vector3(cornerBufB[1].x - gap - cornerBufA[2].x, cornerBufB[1].y - cornerBufA[1].y, 0f);
            }
            ClampToScreen(picker);
        }

        static void Select(ItemProto proto)
        {
            selected = proto;
            lastShownId = int.MinValue;
            lastShownCount = long.MinValue;
            if (icon != null) { icon.sprite = proto.iconSprite; icon.enabled = true; }
            if (nameText != null) nameText.text = proto.name;
            if (statusText != null) statusText.text = "";
        }

        static void ShowState()
        {
            if (infoText == null) return;
            int id = selected == null ? 0 : selected.ID;
            long count = selected == null ? -1 : Count(id);
            if (id == lastShownId && count == lastShownCount) return;
            lastShownId = id;
            lastShownCount = count;
            infoText.text = selected == null ? "Click the slot to choose an item" : "In inventory: " + Amount.Format(count);
        }

        static long Count(int id)
        {
            Player player = GameMain.mainPlayer;
            if (player == null) return 0;
            if (id == SandId) return player.sandCount;
            return player.package != null ? player.package.GetItemCount(id) : 0;
        }

        static void Status(string text, bool error)
        {
            statusText.text = text;
            statusText.color = error ? Bad : Soft;
        }

        static void Give()
        {
            if (selected == null) { Status("Choose an item first.", true); return; }
            int asked = Amount.Parse(amountField.text);
            if (asked == 0) { Status("Enter an amount of 1 or more.", true); return; }
            if (GameMain.history == null || !GameMain.history.ItemUnlocked(selected.ID)) { Status(selected.name + " is not unlocked yet.", true); return; }
            Player player = GameMain.mainPlayer;
            if (player == null || (selected.ID != SandId && player.package == null)) return;
            int added;
            if (selected.ID == SandId)
            {
                long before = player.sandCount;
                player.SetSandCount(before + asked, ESandSource.Other);
                long delta = Math.Max(0L, player.sandCount - before);
                added = delta > int.MaxValue ? int.MaxValue : (int)delta;
            }
            else
            {
                added = player.package.AddItemStacked(selected.ID, asked, 0, out _);
                if (added > 0)
                {
                    player.NotifyPackageAddItem(selected.ID, added, 0);
                    UIItemup.Up(selected.ID, added);  // the replicator's "+N item" notice on the right
                }
            }
            string fullLabel = selected.ID == SandId ? "Soil pile limit reached" : "Inventory full";
            if (added == asked) Status("Added " + Amount.Format(added) + " × " + selected.name + ".", false);
            else if (added == 0) Status(fullLabel + ".", true);
            else Status(fullLabel + ": added " + Amount.Format(added) + " of " + Amount.Format(asked) + ".", true);
        }

        // Same frame and templates as PocketCalc: the generator window with its contents and behaviour removed.
        static void Build()
        {
            var genWin = UIRoot.instance?.uiGame?.generatorWindow;
            if (genWin == null) return;
            var src = genWin.transform;
            var buttonTpl = src.Find("ray-receiver/switch-button-1").gameObject;
            var labelTpl = src.Find("power-network-desc/desc-group/label-1").GetComponent<Text>();
            var valueTpl = src.Find("power-network-desc/desc-group/value-1").GetComponent<Text>();

            win = Object.Instantiate(src.gameObject, src.parent, false);
            win.name = "SupplyDrop";
            Object.DestroyImmediate(win.GetComponent<UIPowerGeneratorWindow>());
            foreach (Transform c in win.transform) if (c.name != "panel-bg") Object.Destroy(c.gameObject);
            // One close button left: the box was sized for two (64 wide), so shrink it to the close button and keep its right edge.
            var box = (RectTransform)win.transform.Find("panel-bg/btn-box");
            UnityEngine.Object.DestroyImmediate(box.Find("menu-wnd-btn").gameObject);
            // 48 wide keeps the frame's slanted left end clear of the 32-wide hover area; right edge and X stay where the game has them.
            box.sizeDelta = new Vector2(48f, box.sizeDelta.y);
            box.anchoredPosition += new Vector2(8f, 0f);
            ((RectTransform)box.Find("close-wnd-btn")).anchoredPosition = new Vector2(8f, 0f);
            StripLocalizers(win);
            Backdrop(win.transform.Find("panel-bg"));
            var close = win.transform.Find("panel-bg/btn-box/close-wnd-btn").GetComponent<Button>();
            close.onClick = new Button.ButtonClickedEvent();
            close.onClick.AddListener(Hide);
            var title = win.transform.Find("panel-bg/title-text").GetComponent<Text>();
            title.text = "Supply Drop";
            title.rectTransform.sizeDelta = new Vector2(200f, title.rectTransform.sizeDelta.y);
            root = (RectTransform)win.transform;
            root.anchoredPosition = new Vector2(440f, 280f);
            root.sizeDelta = new Vector2(Width, Height);

            // Item slot: a glass button with the item's icon; click opens the game's own item picker.
            var slot = NewButton(buttonTpl, root, new Vector2(Left, -50f), new Vector2(64f, 64f), "", 14, Glass, Pick);
            icon = new GameObject("icon", typeof(RectTransform), typeof(Image)).GetComponent<Image>();
            icon.transform.SetParent(slot.transform, false);
            icon.rectTransform.anchorMin = icon.rectTransform.anchorMax = icon.rectTransform.pivot = new Vector2(0.5f, 0.5f);
            icon.rectTransform.sizeDelta = new Vector2(52f, 52f);
            icon.raycastTarget = false;
            icon.enabled = false;
            nameText = NewText(valueTpl, root, new Vector2(Left + 76f, -56f), new Vector2(Inner - 76f, 24f), TextAnchor.MiddleLeft);
            nameText.color = Ink;
            nameText.text = "No item";
            infoText = NewText(labelTpl, root, new Vector2(Left + 76f, -84f), new Vector2(Inner - 76f, 20f), TextAnchor.MiddleLeft);
            infoText.color = Soft;

            var amountLabel = NewText(labelTpl, root, new Vector2(Left, -128f), new Vector2(76f, 32f), TextAnchor.MiddleLeft);
            amountLabel.text = "Amount";
            amountLabel.color = Soft;
            amountField = NewField(valueTpl, root, new Vector2(Left + 76f, -128f), new Vector2(Inner - 76f, 32f));

            float step = (Inner + 6f) / (Presets.Length + 1), key = step - 6f;
            for (int i = 0; i < Presets.Length; i++)
            {
                int n = Presets[i];
                NewButton(buttonTpl, root, new Vector2(Left + i * step, -170f), new Vector2(key, 32f), Amount.Format(n), 15, Glass, () => amountField.text = n.ToString(CultureInfo.InvariantCulture));
            }
            NewButton(buttonTpl, root, new Vector2(Left + Presets.Length * step, -170f), new Vector2(key, 32f), "Stack", 14, Glass, () =>
            {
                if (selected == null) Status("Choose an item first.", true);
                else amountField.text = Math.Max(1, selected.StackSize).ToString(CultureInfo.InvariantCulture);
            });

            NewButton(buttonTpl, root, new Vector2(Left, -214f), new Vector2(Inner, 38f), "Add to inventory", 16, Give_, Give);
            statusText = NewText(labelTpl, root, new Vector2(Left, -258f), new Vector2(Inner, 20f), TextAnchor.MiddleLeft);
            win.SetActive(false);
        }

        static Text NewText(Text tpl, Transform parent, Vector2 pos, Vector2 size, TextAnchor alignment)
        {
            var t = Object.Instantiate(tpl, parent, false);
            StripLocalizers(t.gameObject);
            Place(t.rectTransform, pos, size);
            t.material = null;  // the value template's material overdrives bright colours into a glow
            t.alignment = alignment;
            t.horizontalOverflow = HorizontalWrapMode.Overflow;
            t.raycastTarget = false;
            t.text = "";
            return t;
        }

        static InputField NewField(Text tpl, Transform parent, Vector2 pos, Vector2 size)
        {
            var bg = new GameObject("amount", typeof(RectTransform), typeof(Image)).GetComponent<Image>();
            bg.transform.SetParent(parent, false);
            Place(bg.rectTransform, pos, size);
            bg.color = Well;
            var text = NewText(tpl, bg.transform, new Vector2(10f, 0f), new Vector2(size.x - 20f, size.y), TextAnchor.MiddleLeft);
            text.horizontalOverflow = HorizontalWrapMode.Wrap;  // InputField scrolls the text itself
            text.supportRichText = false;
            text.color = Ink;
            var field = bg.gameObject.AddComponent<InputField>();
            field.textComponent = text;
            field.targetGraphic = bg;
            field.contentType = InputField.ContentType.IntegerNumber;
            field.characterLimit = 9;
            field.caretColor = Ink;
            field.selectionColor = new Color32(253, 150, 94, 110);
            field.text = "1";
            return field;
        }

        static GameObject NewButton(GameObject tpl, Transform parent, Vector2 pos, Vector2 size, string label, int fontSize, Color[] palette, UnityEngine.Events.UnityAction onClick)
        {
            var go = Object.Instantiate(tpl, parent, false);
            StripLocalizers(go);
            go.SetActive(true);
            Place((RectTransform)go.transform, pos, size);
            go.GetComponentInChildren<Text>().text = label;
            var b = go.GetComponent<Button>();
            b.onClick = new Button.ButtonClickedEvent();
            b.onClick.AddListener(onClick);
            var ub = go.GetComponent<UIButton>();
            ub.tips.tipTitle = "";
            ub.tips.tipText = "";
            Style(go, palette, fontSize);
            return go;
        }

        static void Style(GameObject go, Color[] palette, int fontSize)
        {
            var label = go.GetComponentInChildren<Text>();
            foreach (var t in go.GetComponent<UIButton>().transitions)
            {
                if (t.target == null) continue;
                bool isText = t.target is Text;
                t.normalColor = t.disabledColor = isText ? palette[3] : palette[0];
                t.mouseoverColor = isText ? palette[3] : palette[1];
                t.pressedColor = isText ? palette[3] : palette[2];
                t.highlightColorOverride = isText ? AccentInk : Accent;
                t.alphaOnly = false;
                t.mouseoverSize = t.pressedSize = t.highlightSizeMultiplier = 1f;
            }
            go.GetComponent<UIButton>().highlighted = false;  // the cloned template is the receiver's selected mode
            go.GetComponent<Button>().transition = Selectable.Transition.None;
            var fill = go.GetComponent<Image>();
            fill.material = null;  // the template's widget material boosts alpha, so colours would not read as written
            fill.color = palette[0];
            label.color = palette[3];
            label.fontSize = fontSize;
            label.alignment = TextAnchor.MiddleCenter;
            var rt = label.rectTransform;
            rt.anchorMin = Vector2.zero;
            rt.anchorMax = Vector2.one;
            rt.pivot = new Vector2(0.5f, 0.5f);
            rt.anchoredPosition = rt.sizeDelta = Vector2.zero;
        }

        // Deepens the game's glass so text holds on bright ground; first child, so border, title and close button stay on top.
        static void Backdrop(Transform panel)
        {
            var bg = panel.GetComponent<Image>();
            var scrim = new GameObject("scrim", typeof(RectTransform), typeof(Image)).GetComponent<Image>();
            scrim.transform.SetParent(panel, false);
            scrim.transform.SetAsFirstSibling();
            scrim.rectTransform.anchorMin = Vector2.zero;
            scrim.rectTransform.anchorMax = Vector2.one;
            scrim.rectTransform.anchoredPosition = scrim.rectTransform.sizeDelta = Vector2.zero;
            scrim.sprite = bg.sprite;
            scrim.type = bg.type;
            scrim.color = Scrim;
            scrim.raycastTarget = false;
        }

        static void Place(RectTransform rt, Vector2 pos, Vector2 size)
        {
            rt.anchorMin = rt.anchorMax = rt.pivot = new Vector2(0f, 1f);
            rt.anchoredPosition = pos;
            rt.sizeDelta = size;
            rt.localScale = Vector3.one;
        }

        // Cloned game texts would otherwise be reset to their original translation keys.
        static void StripLocalizers(GameObject go)
        {
            foreach (var l in go.GetComponentsInChildren<Localizer>(true)) Object.DestroyImmediate(l);
        }
    }

    public static partial class Patches
    {
        // Esc closes this window instead of opening the Esc menu; the game closes an open item picker first on its own.
        [HarmonyPostfix, HarmonyPatch(typeof(VFInput), nameof(VFInput.UpdateGameStates))]
        static void Escape()
        {
            if (!VFInput.escape || !Plugin.Open || UIItemPicker.isOpened) return;
            VFInput.UseEscape();
            Plugin.Hide();
        }
    }
}

