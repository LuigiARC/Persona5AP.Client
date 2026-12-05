namespace P5RArchipelago;

/// <summary>Read-only decision; the calling FlowScript owns cleanup and field transition.</summary>
internal static class BossEntryPolicy
{
    // these 3 use call_field instead of call_calendar after killing the boss
    public static bool ShouldReturnAfterBoss(PalaceLocation? activePalace, uint featureId) =>
        activePalace is not null && (featureId switch
        {
            900280 => activePalace.Key == "shido",
            900281 => activePalace.Key == "yaldabaoth",
            900282 => activePalace.Key == "maruki",
            _ => false,
        });

    public static bool CanStartChalice(bool palaceAccess, bool cardOwned, bool cardSent) =>
        palaceAccess && cardOwned && cardSent;

    public static bool ShouldReturn(PalaceLocation? activePalace, int requiredTier,
        Func<PalaceLocation, bool> hasItem, Func<PalaceLocation, bool> hasSentCard) =>
        activePalace is not null && activePalace.ProgressiveIndex == requiredTier &&
        (!hasItem(activePalace) || !hasSentCard(activePalace));
}
