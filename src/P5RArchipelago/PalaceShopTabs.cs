namespace P5RArchipelago;

internal sealed partial class ArchipelagoMod
{
    private readonly Native.PalaceShopTabHook? _palaceShopTabHook;
    private int _shopPalaceTier = 1;
    private readonly int[] _shopPalacePages = new int[PalaceShopTiers.Names.Length];
    private PalaceShopTabView? _shopTabView;

    private void BuildPalaceShopPage()
    {
        _shopPalaceTier = Math.Clamp(_shopPalaceTier, 1, PalaceShopTiers.Names.Length);
        var page = PalaceShopTiers.Build(_apClient.MissingNumberedShopLocations(),
            ApClient.ShopLocationBaseId, _apClient.ShopItemCount, _apClient.ShopPalaceTierCount,
            _shopPalaceTier, _apClient.PalaceProgressCount, _shopPalacePages[_shopPalaceTier - 1], ShopRows.Length, _apClient.BalancedShopTiers);
        _shopPalacePages[_shopPalaceTier - 1] = page.Index;
        _numberedShopPage = page.Locations;
        foreach (var cmmId in ShopRows) CacheNumberedShopOffer(cmmId);
        Volatile.Write(ref _shopTabView, new PalaceShopTabView(_shopPalaceTier,
            PalaceShopTiers.Names.Length, _apClient.ShopPalaceTierCount,
            Math.Clamp(_apClient.PalaceProgressCount, 0, PalaceShopTiers.Names.Length),
            page.Index, page.Count, page.Remaining));
    }

    private void ChangePalaceShopPage(int tierDelta, int pageDelta)
    {
        if (tierDelta != 0)
            _shopPalaceTier = (_shopPalaceTier - 1 + tierDelta + PalaceShopTiers.Names.Length) %
                PalaceShopTiers.Names.Length + 1;
        else
        {
            var page = PalaceShopTiers.Build(_apClient.MissingNumberedShopLocations(),
                ApClient.ShopLocationBaseId, _apClient.ShopItemCount, _apClient.ShopPalaceTierCount,
                _shopPalaceTier, _apClient.PalaceProgressCount, _shopPalacePages[_shopPalaceTier - 1], ShopRows.Length, _apClient.BalancedShopTiers);
            _shopPalacePages[_shopPalaceTier - 1] = (page.Index + pageDelta + page.Count) % page.Count;
        }
        BuildPalaceShopPage();
        _log.Info($"Shop tab: {PalaceShopTiers.Names[_shopPalaceTier - 1]}, page {_shopPalacePages[_shopPalaceTier - 1] + 1}.");
    }

    private int CacheNumberedShopOffer(ushort cmmId)
    {
        var index = Array.IndexOf(ShopRows, cmmId);
        var id = index >= 0 && index < _numberedShopPage.Length ? _numberedShopPage[index] : 0;
        var locked = _shopPalaceTier > _apClient.PalaceProgressCount;
        var inLogic = _shopPalaceTier <= _apClient.ShopPalaceTierCount;
        var unavailable = !inLogic ? "Not in logic" : _palaceShopTabHook is not null && _numberedShopPage.Length == 0
            ? locked ? "Palace locked" : "No items remaining"
            : "Unavailable";
        lock (_confidantShopLock)
            _confidantShopOffers[cmmId] = new ConfidantShopOffer(cmmId, 0,
                id > 0 ? (short)1 : (short)0,
                id > 0 ? ShopItemText.Name(_apClient.ShopRewardName(id)) : unavailable,
                id > 0 ? _apClient.ShopPrice(id) : 1, id > 0 ? [id] : [],
                id > 0 ? _apClient.ShopDescription(id) : !inLogic
                    ? "This Palace is beyond the selected goal." : locked
                    ? $"Requires Palace Access tier {_shopPalaceTier}." : "No available shop checks.");
        return id > 0 ? 1 : 0;
    }
}
