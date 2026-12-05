namespace P5RArchipelago;

internal sealed record PalaceShopPage(long[] Locations, int Index, int Count, int Remaining, bool Unlocked);

internal sealed record PalaceShopTabView(int Tier, int TierCount, int UnlockedTiers,
    int Page, int PageCount, int Remaining);

internal static class PalaceShopTiers
{
    public static readonly string[] Names =
        ["Kamoshida", "Madarame", "Kaneshiro", "Futaba", "Okumura", "Niijima", "Shido", "Maruki"];

    public static int Tier(int index, int itemCount, int tierCount, bool balanced = false) =>
        balanced
            ? 1 + index * Math.Clamp(tierCount, 1, 8) / Math.Max(1, itemCount)
            : 1 + index * (Math.Clamp(tierCount, 1, 8) - 1) / Math.Max(1, itemCount - 1);

    public static PalaceShopPage Build(IEnumerable<long> missing, long baseId, int itemCount,
        int tierCount, int tier, int unlockedTiers, int page, int capacity, bool balanced = false)
    {
        var locations = missing.Where(id => id >= baseId && id < baseId + itemCount &&
            Tier(checked((int)(id - baseId)), itemCount, tierCount, balanced) == tier).Order().ToArray();
        var pages = Math.Max(1, (locations.Length + capacity - 1) / capacity);
        page = Math.Clamp(page, 0, pages - 1);
        var unlocked = tier <= unlockedTiers;
        return new(unlocked ? locations.Skip(page * capacity).Take(capacity).ToArray() : [],
            page, pages, locations.Length, unlocked);
    }
}
