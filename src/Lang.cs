using System.Collections.Generic;

namespace SupplyDrop
{
    public enum Language { English, Chinese, Turkish }

    // The window's own texts; the English text is the key. Item names are the game's.
    public static class Lang
    {
        public static Language Current = Language.English;

        // English -> { Chinese, Turkish }
        static readonly Dictionary<string, string[]> texts = new Dictionary<string, string[]>
        {
            ["No item"] = new[] { "未选择物品", "Ürün seçilmedi" },
            ["Click the slot to choose an item"] = new[] { "点击格子选择物品", "Seçmek için kutuya tıkla" },
            ["In inventory: {0}"] = new[] { "背包中：{0}", "Envanterde: {0}" },
            ["Amount"] = new[] { "数量", "Miktar" },
            ["Stack"] = new[] { "一组", "Yığın" },
            ["Add to inventory"] = new[] { "放入背包", "Envantere ekle" },
            ["Choose an item first."] = new[] { "请先选择物品。", "Önce bir ürün seç." },
            ["Enter an amount of 1 or more."] = new[] { "请输入不小于 1 的数量。", "1 ya da daha büyük bir miktar gir." },
            ["{0} is not unlocked yet."] = new[] { "{0}尚未解锁。", "{0} henüz açılmadı." },
            ["Added {0} × {1}."] = new[] { "已放入 {0} × {1}。", "{0} × {1} eklendi." },
            ["Inventory full."] = new[] { "背包已满。", "Envanter dolu." },
            ["Inventory full: added {0} of {1}."] = new[] { "背包已满：已放入 {0} / {1}。", "Envanter dolu: {0} / {1} eklendi." },
            ["Soil pile limit reached."] = new[] { "沙土已达上限。", "Toprak sınırına ulaşıldı." },
            ["Soil pile limit reached: added {0} of {1}."] = new[] { "沙土已达上限：已增加 {0} / {1}。", "Toprak sınırı doldu: {0} / {1} eklendi." },
        };

        public static string T(string english)
        {
            int idx = (int)Current - 1;
            return idx >= 0 && texts.TryGetValue(english, out var t) && idx < t.Length ? t[idx] : english;
        }

        public static string F(string english, params object[] args) => string.Format(System.Globalization.CultureInfo.InvariantCulture, T(english), args);

        public static IEnumerable<KeyValuePair<string, string[]>> All => texts;
    }
}
