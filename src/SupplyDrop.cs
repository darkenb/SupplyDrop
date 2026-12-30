using System;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;
using BepInEx;
using BepInEx.Configuration;
using HarmonyLib;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using Object = UnityEngine.Object;

[assembly: AssemblyVersion("1.1.0.0")]
[assembly: AssemblyFileVersion("1.1.0.0")]
[assembly: AssemblyInformationalVersion("1.1.0")]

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

    // Items added last, newest first, kept in the config as "1101,1202".
    public static class Recent
    {
        public const int Max = 8;

        public static List<int> Parse(string text)
        {
            var ids = new List<int>();
            foreach (var part in (text ?? "").Split(','))
                if (int.TryParse(part, NumberStyles.None, CultureInfo.InvariantCulture, out int id) && id > 0 && !ids.Contains(id) && ids.Count < Max) ids.Add(id);
            return ids;
        }

        public static string Add(string text, int id)
        {
            var ids = Parse(text);
            ids.Remove(id);
            ids.Insert(0, id);
            return string.Join(",", ids.GetRange(0, Math.Min(Max, ids.Count)));
        }
    }

    [BepInPlugin("bug.dsp.supplydrop", "SupplyDrop", "1.1.0")]
    public partial class Plugin : BaseUnityPlugin
    {
        const int SandId = 1099;  // soil pile: the game keeps it as a counter, not an inventory item
        const float Left = 34f /* the drawn frame lies 15 inside the window */, Width = 368f, Inner = Width - 2 * Left;
        const float Top = -92f, RecentTop = Top - 74f;  // above Top: the title and the language buttons
        static readonly int[] Presets = { 1, 10, 100, 1000 };
        // Tokens from the game's own window, as in PocketCalc. Palette order: rest, hover, pressed, text.
        static readonly Color Ink = new Color32(232, 246, 252, 255), Soft = new Color32(176, 208, 220, 255), Accent = new Color32(253, 150, 94, 255), AccentInk = new Color32(28, 14, 6, 255), Scrim = new Color32(4, 22, 30, 168), Well = new Color32(0, 10, 16, 120), Bad = new Color32(255, 150, 130, 255);
        static readonly Color[] Glass = { new Color32(167, 233, 255, 56), new Color32(167, 233, 255, 92), new Color32(167, 233, 255, 32), Ink };
        static readonly Color[] Give_ = { Accent, new Color32(255, 174, 128, 255), new Color32(226, 128, 76, 255), AccentInk };
        static ConfigEntry<KeyboardShortcut> hotkey;
        static ConfigEntry<string> recent;
        static ConfigEntry<Language> language;
        static readonly GameObject[] recentButtons = new GameObject[Recent.Max];
        static readonly Image[] recentIcons = new Image[Recent.Max];
        static readonly int[] recentIds = new int[Recent.Max];
        static GameObject win;
        static RectTransform root, body;  // body: everything under the row of recent items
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
            recent = Config.Bind("General", "RecentItems", "", "Ids of the items added last, newest first; shown as quick buttons in the window.");
            language = Config.Bind("General", "Language", Language.English, "Language of the window; also chosen in the window.");
            Lang.Current = language.Value;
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
            root = body = null;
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
            if (nameText != null) nameText.text = Lang.T("No item");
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
            Reveal();
            if (selected == null) Pick();
        }

        static void SetLanguage(Language l)
        {
            if (l == Lang.Current) return;
            language.Value = Lang.Current = l;
            var at = root.anchoredPosition;
            string amount = amountField.text;
            win.SetActive(false);
            Object.Destroy(win);
            Build();
            root.anchoredPosition = at;
            amountField.text = amount;
            Reveal();
            if (selected != null) Select(selected);
        }

        static void Reveal()
        {
            win.SetActive(true);
            win.transform.SetAsLastSibling();
            ShowRecent();
            ClampToScreen(root);
            statusText.text = "";
            lastShownId = int.MinValue;
            lastShownCount = long.MinValue;
        }

        // Mods take an item out of the game by clearing its place in the item grid. The soil pile never has one.
        public static bool InGame(int id, int gridIndex) => gridIndex >= 1101 || id == SandId;

        // Only items this save has unlocked; the others stay in the list for the saves that have them.
        static void ShowRecent()
        {
            int shown = 0;
            foreach (int id in Recent.Parse(recent.Value))
            {
                var item = LDB.items.Select(id);
                if (item == null || !InGame(id, item.GridIndex) || GameMain.history == null || !GameMain.history.ItemUnlocked(id)) continue;
                recentIds[shown] = id;
                recentIcons[shown].sprite = item.iconSprite;
                var tips = recentButtons[shown].GetComponent<UIButton>().tips;
                tips.type = UIButton.ItemTipType.Item;
                tips.itemId = id;
                tips.corner = 3;
                tips.offset = new Vector2(0f, 8f);
                recentButtons[shown].GetComponent<UIButton>().tips = tips;
                recentButtons[shown++].SetActive(true);
            }
            float top = RecentTop - (shown > 0 ? 46f : 0f);  // no gap where there is no row
            body.anchoredPosition = new Vector2(0f, top);
            root.sizeDelta = new Vector2(Width, -top + 148f + 28f);
            for (; shown < Recent.Max; shown++) recentButtons[shown].SetActive(false);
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
            infoText.text = selected == null ? Lang.T("Click the slot to choose an item") : Lang.F("In inventory: {0}", Amount.Format(count));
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
            if (selected == null) { Status(Lang.T("Choose an item first."), true); return; }
            int asked = Amount.Parse(amountField.text);
            if (asked == 0) { Status(Lang.T("Enter an amount of 1 or more."), true); return; }
            if (GameMain.history == null || !GameMain.history.ItemUnlocked(selected.ID)) { Status(Lang.F("{0} is not unlocked yet.", selected.name), true); return; }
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
            if (added > 0) { recent.Value = Recent.Add(recent.Value, selected.ID); ShowRecent(); }
            bool sand = selected.ID == SandId;
            if (added == asked) Status(Lang.F("Added {0} × {1}.", Amount.Format(added), selected.name), false);
            else if (added == 0) Status(Lang.T(sand ? "Soil pile limit reached." : "Inventory full."), true);
            else Status(Lang.F(sand ? "Soil pile limit reached: added {0} of {1}." : "Inventory full: added {0} of {1}.", Amount.Format(added), Amount.Format(asked)), true);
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

            var names = new[] { "EN", "中文", "TR" };
            for (int i = 0; i < names.Length; i++)
            {
                var l = (Language)i;
                NewButton(buttonTpl, root, new Vector2(Width - Left - 146f + i * 50f, -58f), new Vector2(46f, 24f), names[i], 14, Glass, () => SetLanguage(l)).GetComponent<UIButton>().highlighted = l == Lang.Current;
            }

            // Item slot: a glass button with the item's icon; click opens the game's own item picker.
            var slot = NewButton(buttonTpl, root, new Vector2(Left, Top), new Vector2(64f, 64f), "", 14, Glass, Pick);
            icon = SlotIcon(slot.transform, 52f);
            icon.enabled = false;
            nameText = NewText(valueTpl, root, new Vector2(Left + 76f, Top - 6f), new Vector2(Inner - 76f, 24f), TextAnchor.MiddleLeft);
            nameText.color = Ink;
            nameText.text = Lang.T("No item");
            infoText = NewText(labelTpl, root, new Vector2(Left + 76f, Top - 34f), new Vector2(Inner - 76f, 20f), TextAnchor.MiddleLeft);
            infoText.color = Soft;

            // Recently added items; empty until something was added.
            float cell = (Inner + 4f) / Recent.Max;
            for (int i = 0; i < Recent.Max; i++)
            {
                int n = i;
                recentButtons[i] = NewButton(buttonTpl, root, new Vector2(Left + i * cell, RecentTop), new Vector2(cell - 4f, cell - 4f), "", 14, Glass, () =>
                {
                    var item = LDB.items.Select(recentIds[n]);
                    if (item != null) Select(item);
                });
                recentIcons[i] = SlotIcon(recentButtons[i].transform, cell - 8f);
            }

            body = (RectTransform)new GameObject("body", typeof(RectTransform)).transform;
            body.SetParent(root, false);
            Place(body, new Vector2(0f, RecentTop), new Vector2(Width, 0f));
            var amountLabel = NewText(labelTpl, body, new Vector2(Left, 0f), new Vector2(76f, 32f), TextAnchor.MiddleLeft);
            amountLabel.text = Lang.T("Amount");
            amountLabel.color = Soft;
            amountField = NewField(valueTpl, body, new Vector2(Left + 76f, 0f), new Vector2(Inner - 76f, 32f));

            float step = (Inner + 6f) / (Presets.Length + 1), key = step - 6f;
            for (int i = 0; i < Presets.Length; i++)
            {
                int n = Presets[i];
                NewButton(buttonTpl, body, new Vector2(Left + i * step, -42f), new Vector2(key, 32f), Amount.Format(n), 15, Glass, () => amountField.text = n.ToString(CultureInfo.InvariantCulture));
            }
            NewButton(buttonTpl, body, new Vector2(Left + Presets.Length * step, -42f), new Vector2(key, 32f), Lang.T("Stack"), 14, Glass, () =>
            {
                if (selected == null) Status(Lang.T("Choose an item first."), true);
                else amountField.text = Math.Max(1, selected.StackSize).ToString(CultureInfo.InvariantCulture);
            });

            NewButton(buttonTpl, body, new Vector2(Left, -84f), new Vector2(Inner, 38f), Lang.T("Add to inventory"), 16, Give_, Give);
            statusText = NewText(labelTpl, body, new Vector2(Left, -128f), new Vector2(Inner, 20f), TextAnchor.MiddleLeft);
            win.SetActive(false);
        }

        static Image SlotIcon(Transform parent, float size)
        {
            var image = new GameObject("icon", typeof(RectTransform), typeof(Image)).GetComponent<Image>();
            image.transform.SetParent(parent, false);
            image.rectTransform.anchorMin = image.rectTransform.anchorMax = image.rectTransform.pivot = new Vector2(0.5f, 0.5f);
            image.rectTransform.sizeDelta = new Vector2(size, size);
            image.raycastTarget = false;
            return image;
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

