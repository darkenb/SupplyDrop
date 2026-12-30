using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using UnityEngine;
using UnityEngine.UI;

namespace SupplyDrop
{
    public partial class Plugin
    {
        static readonly Dictionary<RectTransform, Vector2> positions = new();
        static RectTransform frame, content;
        static Vector2 frameSize, contentSize;
        static GameObject nextPage;
        static readonly List<GameObject> hiddenTabs = new();

        // CommonAPI is optional. Use its actual tab IDs, preserving Astral's visual order.
        static Dictionary<int, RectTransform> Tabs(UIItemPicker picker)
        {
            var tabs = new Dictionary<int, RectTransform> {
                [1] = (RectTransform)picker.typeButton1.transform,
                [2] = (RectTransform)picker.typeButton2.transform
            };
            foreach (var component in picker.pickerTrans.GetComponentsInChildren<MonoBehaviour>(true))
            {
                if (component == null || component.GetType().Name != "UITabButton") continue;
                if (AccessTools.Field(component.GetType(), "tabIndex")?.GetValue(component) is int id)
                    tabs[id] = (RectTransform)component.transform;
            }
            return tabs;
        }

        // Recipe-only tabs (GenesisBook's Catalysis, Recycling...) hold no items here: hide them, then wrap the rest.
        static void WrapTabs(UIItemPicker picker)
        {
            var panel = picker.pickerTrans;
            var all = Tabs(picker);
            var used = new HashSet<int> { 1 };
            var recipes = RecipeGrids(all);
            var icons = GameMain.iconSet.itemIconIndex;
            foreach (var item in LDB.items.dataArray)
            {
                int grid = Grid(item, all, recipes, icons);
                if (grid > 0) used.Add(grid / 1000);
            }
            foreach (var pair in all)
            {
                if (used.Contains(pair.Key) || !pair.Value.gameObject.activeSelf) continue;
                pair.Value.gameObject.SetActive(false);
                hiddenTabs.Add(pair.Value.gameObject);
            }
            if (!used.Contains(Traverse.Create(picker).Field<int>("currentType").Value)) AccessTools.Method(typeof(UIItemPicker), "OnTypeButtonClick")?.Invoke(picker, new object[] { 1 });
            var tabs = all.Where(p => used.Contains(p.Key)).Select(p => p.Value)
                .OrderBy(t => panel.InverseTransformPoint(t.position).x).ToArray();
            int fit = Math.Max(1, (int)((panel.rect.width - 40) / 70));
            if (tabs.Length <= fit && hiddenTabs.Count == 0) return;
            foreach (var tab in tabs) positions[tab] = tab.anchoredPosition;
            int rows = (tabs.Length + fit - 1) / fit;
            if (rows > 1)
            {
                var grid = picker.transform.Find("content") as RectTransform;
                if (grid == null) return;
                frame = panel;
                frameSize = frame.sizeDelta;
                content = grid;
                contentSize = grid.sizeDelta;
                positions[grid] = grid.anchoredPosition;
                float height = grid.rect.height;
                frame.sizeDelta += Vector2.up * (80 * (rows - 1));
                grid.SetSizeWithCurrentAnchors(RectTransform.Axis.Vertical, height);
                // Pin the real grid to the bottom independently of the prefab's anchors.
                grid.position += panel.TransformVector(Vector3.up * (panel.rect.yMin + 26 -
                    panel.InverseTransformPoint(grid.TransformPoint(new Vector3(0, grid.rect.yMin, 0))).y));
            }
            // The longest row fills the window's width; a few tabs stay together on the left.
            int longest = (tabs.Length + rows - 1) / rows;
            float pitch = Math.Max(70f, Math.Min(120f, (panel.rect.width - 40) / longest));
            for (int i = 0; i < tabs.Length; i++)
            {
                var tab = tabs[i];
                // Rows differ by at most one tab (the longer ones on top), each centred on its own count.
                int Start(int r) => (r * tabs.Length + rows - 1) / rows;
                int row = 0;
                while (Start(row + 1) <= i) row++;
                int first = Start(row), count = Start(row + 1) - first;
                var center = new Vector3(panel.rect.xMin + 20 + (i - first + (longest - count + 1) * .5f) * pitch,
                    panel.rect.yMax - 75 - 80 * row, 0);
                tab.position += panel.TransformPoint(center) - tab.TransformPoint(tab.rect.center);
            }
        }

        internal static void RestorePicker()
        {
            if (frame != null) frame.sizeDelta = frameSize;
            if (content != null) content.sizeDelta = contentSize;
            foreach (var pair in positions)
                if (pair.Key != null) pair.Key.anchoredPosition = pair.Value;
            positions.Clear();
            foreach (var tab in hiddenTabs) if (tab != null) tab.SetActive(true);
            hiddenTabs.Clear();
            frame = content = null;
            RemovePageButton();
        }

        static void RemovePageButton()
        {
            if (nextPage == null) return;
            nextPage.SetActive(false);
            UnityEngine.Object.Destroy(nextPage);
            nextPage = null;
        }

        // Keep native slots first. Pack collisions and out-of-bounds rows into
        // free slots, then additional pages, without writing to the global LDB.
        public static int[] Slots(int[] grids, int width, int capacity)
        {
            var slots = Enumerable.Repeat(-1, grids.Length).ToArray();
            var used = new bool[capacity];
            for (int i = 0; i < grids.Length; i++)
            {
                int row = grids[i] % 1000 / 100 - 1, col = grids[i] % 100 - 1;
                int index = row * width + col;
                if (row < 0 || col < 0 || col >= width || index >= capacity || used[index]) continue;
                slots[i] = index;
                used[index] = true;
            }
            int free = 0;
            for (int i = 0; i < slots.Length; i++)
            {
                if (slots[i] >= 0) continue;
                while (free < capacity && used[free]) free++;
                slots[i] = free++;
            }
            return slots;
        }

        static Dictionary<int, int> RecipeGrids(Dictionary<int, RectTransform> tabs)
        {
            var recipes = new Dictionary<int, int>();
            foreach (var recipe in LDB.recipes.dataArray)
                if (recipe?.Results != null && tabs.ContainsKey(recipe.GridIndex / 1000))
                    foreach (var id in recipe.Results)
                        if (!recipes.ContainsKey(id)) recipes[id] = recipe.GridIndex;
            return recipes;
        }

        // Grid position an unlocked item is shown at, 0 when it is not shown. Items whose tab does not exist fall back to a recipe's tab, then Items.
        static int Grid(ItemProto item, Dictionary<int, RectTransform> tabs, Dictionary<int, int> recipes, uint[] icons)
        {
            if (item == null || !InGame(item.ID, item.GridIndex) || item.ID <= 0 || item.ID >= icons.Length || !GameMain.history.ItemUnlocked(item.ID)) return 0;
            int grid = item.GridIndex;
            if (!tabs.ContainsKey(grid / 1000) && !recipes.TryGetValue(item.ID, out grid)) grid = 1000;
            return grid;
        }

        internal static void Fill(UIItemPicker picker, int type, ItemProto[] items, uint[] indices)
        {
            if (picker.onReturn != OnPicked) return;
            RemovePageButton();
            var tabs = Tabs(picker);
            var icons = GameMain.iconSet.itemIconIndex;
            var rect = picker.iconImage.rectTransform.rect;
            int width = Math.Max(1, Mathf.RoundToInt(rect.width / 46));
            int capacity = Math.Min(Math.Min(items.Length, indices.Length), width * Mathf.RoundToInt(rect.height / 46));
            if (capacity <= 0) return;
            var recipes = RecipeGrids(tabs);
            var list = new List<ItemProto>();
            var grids = new List<int>();
            foreach (var item in LDB.items.dataArray)
            {
                int grid = Grid(item, tabs, recipes, icons);
                if (grid == 0 || grid / 1000 != type) continue;
                list.Add(item);
                grids.Add(grid);
            }
            var slots = Slots(grids.ToArray(), width, capacity);
            int pages = Math.Max(1, (list.Count + capacity - 1) / capacity);
            int page = 0;
            void Draw()
            {
                Array.Clear(items, 0, items.Length);
                Array.Clear(indices, 0, indices.Length);
                for (int i = 0; i < list.Count; i++)
                {
                    if (slots[i] / capacity != page) continue;
                    int slot = slots[i] % capacity;
                    items[slot] = list[i];
                    indices[slot] = icons[list[i].ID];
                }
                if (nextPage != null) nextPage.GetComponentInChildren<Text>().text = (page + 1) + "/" + pages + "  >";
            }
            if (pages > 1)
            {
                var tpl = UIRoot.instance.uiGame.generatorWindow.transform.Find("ray-receiver/switch-button-1").gameObject;
                nextPage = NewButton(tpl, picker.pickerTrans, new Vector2(picker.pickerTrans.rect.width - 168, -7),
                    new Vector2(100, 28), "", 15, Glass, () => { page = (page + 1) % pages; Draw(); });
            }
            Draw();
        }
    }

    public static partial class Patches
    {
        [HarmonyPostfix, HarmonyPriority(Priority.Last), HarmonyPatch(typeof(UIItemPicker), "RefreshIcons")]
        static void Refresh(UIItemPicker __instance, int ___currentType, ItemProto[] ___protoArray, uint[] ___indexArray)
            => Plugin.Fill(__instance, ___currentType, ___protoArray, ___indexArray);

        [HarmonyPostfix, HarmonyPatch(typeof(UIItemPicker), "_OnClose")]
        static void Closed() => Plugin.RestorePicker();
    }
}
