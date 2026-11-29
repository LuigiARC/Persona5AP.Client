namespace P5RArchipelago;

internal sealed partial class ArchipelagoMod
{
    private readonly InventoryRewardReceiver _rescueRewards;
    private readonly Native.HubMenuHotkey? _rescueMenuHotkey;
    private string _rescueNotice = "";

    private string? GetRescueMenuText(ushort item) => item == 0x4FB0 ? _rescueNotice : null;

    private int? RescueMenuFeature(uint id)
    {
        if (id == 900260)
        {
            var pending = _apClient.PendingRescueClaimCount;
            _rescueNotice = pending > 0 ? $"{pending} rescue rewards to resume. Select any reclaim." :
                $"Last Claim All: {_apClient.RescueClaimCount(RescueClaimScope.Last)} / This run: {_apClient.RescueClaimCount(RescueClaimScope.SinceGameStart)} / All: {_apClient.RescueClaimCount(RescueClaimScope.All)}";
            return 1;
        }
        if (id is < 900261 or > 900263) return null;
        if (!_loadedSaveSlot.HasValue || Volatile.Read(ref _hubMenuOpen) == 0 ||
            Volatile.Read(ref _connectionBusy) != 0 || _automaticRewards?.Busy == true) return 0;
        var scope = (RescueClaimScope)(id - 900261);
        var count = _apClient.QueueRescueClaims(scope);
        if (count == 0) { _rescueNotice = "No items to reclaim in this group."; return 0; }
        var claimed = _rescueRewards.Apply(int.MaxValue);
        var remaining = _apClient.PendingRescueClaimCount;
        _rescueNotice = remaining > 0 ? $"Reclaimed {claimed}; {remaining} left. Select any reclaim to resume." :
            $"Reclaimed {claimed} reward(s).";
        _log.Info($"Rescue Menu: scope {scope}, recovered {claimed} reward(s), {remaining} remain.");
        return claimed;
    }
}
