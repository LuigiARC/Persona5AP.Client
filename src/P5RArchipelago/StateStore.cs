using System.Text.Json;

namespace P5RArchipelago;

internal sealed class StateStore
{
    private readonly string _path;
    private readonly string _serverAddress;
    private readonly string _slotName;
    private readonly string _catalogIdentity;
    private readonly Log _log;
    private readonly object _lock = new();
    private ClientState _state;

    public StateStore(string path, string serverAddress, string slotName, string catalogIdentity, Log log)
    {
        _path = path;
        _serverAddress = serverAddress;
        _slotName = slotName;
        _catalogIdentity = catalogIdentity;
        _log = log;
        _state = LoadMatchingState();
    }

    public int NextReceivedItemIndex
    {
        get { lock (_lock) return _state.NextReceivedItemIndex; }
    }

    public long[] PendingLocations
    {
        get { lock (_lock) return [.. _state.PendingLocations]; }
    }

    public bool GoalReported
    {
        get { lock (_lock) return _state.GoalReported; }
    }

    public int ProgressiveAccessCount
    {
        get { lock (_lock) return _state.ProgressiveAccessCount; }
    }

    public int ProgressiveCallingCardCount
    {
        get { lock (_lock) return _state.ProgressiveCallingCardCount; }
    }

    public int ProgressiveMementosAccessCount
    {
        get { lock (_lock) return _state.ProgressiveMementosAccessCount; }
    }

    public bool DepthsCallingCardSent
    {
        get { lock (_lock) return _state.DepthsCallingCardSent; }
    }

    public void MarkDepthsCallingCardSent()
    {
        lock (_lock)
        {
            if (_state.DepthsCallingCardSent) return;
            _state.DepthsCallingCardSent = true;
            SaveLocked();
        }
    }

    public int RecordProgressiveAccessItem(int nextReceivedItemIndex)
    {
        lock (_lock)
        {
            RequireNextReceivedItemIndex(nextReceivedItemIndex);
            _state.ProgressiveAccessCount++;
            _state.NextReceivedItemIndex = nextReceivedItemIndex;
            SaveLocked();
            return _state.ProgressiveAccessCount;
        }
    }

    public int RecordProgressiveCallingCardItem(int nextReceivedItemIndex)
    {
        lock (_lock)
        {
            RequireNextReceivedItemIndex(nextReceivedItemIndex);
            _state.ProgressiveCallingCardCount++;
            _state.NextReceivedItemIndex = nextReceivedItemIndex;
            SaveLocked();
            return _state.ProgressiveCallingCardCount;
        }
    }

    public int RecordProgressiveMementosAccessItem(int nextReceivedItemIndex)
    {
        lock (_lock)
        {
            RequireNextReceivedItemIndex(nextReceivedItemIndex);
            _state.ProgressiveMementosAccessCount++;
            _state.NextReceivedItemIndex = nextReceivedItemIndex;
            SaveLocked();
            return _state.ProgressiveMementosAccessCount;
        }
    }

    public bool HasReceivedPartyRecruitItem(long itemId)
    {
        lock (_lock) return _state.ReceivedPartyRecruitItemIds.Contains(itemId);
    }

    public void RecordPartyRecruitItem(int nextReceivedItemIndex, long itemId)
    {
        lock (_lock)
        {
            RequireNextReceivedItemIndex(nextReceivedItemIndex);
            _state.ReceivedPartyRecruitItemIds.Add(itemId);
            _state.NextReceivedItemIndex = nextReceivedItemIndex;
            SaveLocked();
        }
    }

    public int RecordPartyLevelItem(int nextReceivedItemIndex, int levels)
    {
        if (levels is not (1 or 3 or 5))
            throw new ArgumentOutOfRangeException(nameof(levels));
        lock (_lock)
        {
            RequireNextReceivedItemIndex(nextReceivedItemIndex);
            _state.PartyLevelCreditsReceived += levels;
            _state.NextReceivedItemIndex = nextReceivedItemIndex;
            SaveLocked();
            return _state.PartyLevelCreditsReceived;
        }
    }

    /// <summary>Returns an absolute native level target for one member. A pending target is
    /// committed only after a later hub pass observes that the game reached it, making an
    /// interrupted level write safe to retry without applying the reward twice.</summary>
    public int PreparePartyLevelTarget(int member, int currentLevel)
    {
        if (member is < 1 or > 10 || currentLevel is < 1 or > 99)
            return Math.Clamp(currentLevel, 0, 99);

        lock (_lock)
        {
            var changed = false;
            if (_state.PartyLevelPendingByMember.TryGetValue(member, out var pending))
            {
                if (currentLevel < pending.ExpectedLevel)
                {
                    // Fold newly received rewards into an interrupted target instead of
                    // requiring several hub visits to work through stale pending batches.
                    var extra = _state.PartyLevelCreditsReceived -
                        _state.PartyLevelCreditsAppliedByMember.GetValueOrDefault(member) - pending.Credits;
                    if (extra > 0)
                    {
                        pending.Credits += extra;
                        pending.ExpectedLevel = Math.Min(99, pending.ExpectedLevel + extra);
                        SaveLocked();
                    }
                    return pending.ExpectedLevel;
                }

                _state.PartyLevelCreditsAppliedByMember[member] =
                    _state.PartyLevelCreditsAppliedByMember.GetValueOrDefault(member) + pending.Credits;
                _state.PartyLevelAchievedFloorByMember[member] = Math.Max(
                    _state.PartyLevelAchievedFloorByMember.GetValueOrDefault(member), pending.ExpectedLevel);
                _state.PartyLevelPendingByMember.Remove(member);
                changed = true;
            }

            var applied = _state.PartyLevelCreditsAppliedByMember.GetValueOrDefault(member);
            var outstanding = _state.PartyLevelCreditsReceived - applied;
            var baseline = Math.Max(currentLevel,
                _state.PartyLevelAchievedFloorByMember.GetValueOrDefault(member));
            if (outstanding <= 0 && currentLevel >= baseline)
            {
                if (changed) SaveLocked();
                return currentLevel;
            }

            var target = Math.Min(99, baseline + Math.Max(0, outstanding));
            _state.PartyLevelPendingByMember[member] = new PartyLevelPendingApplication
            {
                Credits = Math.Max(0, outstanding),
                ExpectedLevel = target,
            };
            SaveLocked();
            return target;
        }
    }

    public bool HasReceivedMergedPalaceItem(long itemId)
    {
        lock (_lock) return _state.ReceivedMergedPalaceItemIds.Contains(itemId);
    }

    public void RecordMergedPalaceItem(int nextReceivedItemIndex, long itemId)
    {
        lock (_lock)
        {
            RequireNextReceivedItemIndex(nextReceivedItemIndex);
            _state.ReceivedMergedPalaceItemIds.Add(itemId);
            _state.NextReceivedItemIndex = nextReceivedItemIndex;
            SaveLocked();
        }
    }

    public int ConfidantHangoutsUsedFor(int cmmId)
    {
        lock (_lock) return _state.ConfidantHangoutsUsedByCmmId.GetValueOrDefault(cmmId);
    }

    public void IncrementConfidantHangoutsUsed(int cmmId)
    {
        lock (_lock)
        {
            _state.ConfidantHangoutsUsedByCmmId[cmmId] =
                _state.ConfidantHangoutsUsedByCmmId.GetValueOrDefault(cmmId) + 1;
            SaveLocked();
        }
    }

    public int IncrementMementosChestsOpened(int path)
    {
        lock (_lock)
        {
            if (path is < 1 or > 9) throw new ArgumentOutOfRangeException(nameof(path));
            _state.MementosChestsOpenedByPath[path - 1]++;
            SaveLocked();
            return _state.MementosChestsOpenedByPath[path - 1];
        }
    }

    public int MementosChestsOpenedForPath(int path)
    {
        lock (_lock)
        {
            if (path is < 1 or > 9) return 0;
            return _state.MementosChestsOpenedByPath[path - 1];
        }
    }

    public long[] PendingTvBundleItemIds
    {
        get { lock (_lock) return [.. _state.PendingTvBundleItemIds]; }
    }

    public bool HasPendingInventoryRewards
    {
        get { lock (_lock) return _state.PendingTvBundleItemIds.Count > 0; }
    }

    public (long ItemId, int ContentIndex)? PendingInventoryReward
    {
        get
        {
            lock (_lock) return _state.PendingTvBundleItemIds.Count == 0 ? null :
                (_state.PendingTvBundleItemIds[0], _state.PendingTvBundleContentIndex);
        }
    }

    public void AdvanceInventoryReward(long itemId, int expectedContentIndex)
    {
        lock (_lock)
        {
            if (_state.PendingTvBundleItemIds.Count == 0 || _state.PendingTvBundleItemIds[0] != itemId ||
                _state.PendingTvBundleContentIndex != expectedContentIndex)
                throw new InvalidOperationException("Pending inventory reward changed during delivery.");
            _state.PendingTvBundleContentIndex++;
            _state.PendingTvBundleContentIndices[0] = _state.PendingTvBundleContentIndex;
            SaveLocked();
        }
    }

    public int BootstrapPreparationVersion
    {
        get { lock (_lock) return _state.BootstrapPreparationVersion; }
    }

    public (int Major, uint? SaveSlot) ActiveApPalace
    {
        get { lock (_lock) return (_state.ActiveApPalaceMajor, _state.ActiveApPalaceSaveSlot); }
    }

    public void SetActiveApPalace(int major, uint? saveSlot)
    {
        lock (_lock)
        {
            _state.ActiveApPalaceMajor = major;
            _state.ActiveApPalaceSaveSlot = saveSlot;
            SaveLocked();
        }
    }

    public void ClearActiveApPalace()
    {
        lock (_lock)
        {
            if (_state.ActiveApPalaceMajor == 0 && _state.ActiveApPalaceSaveSlot is null) return;
            _state.ActiveApPalaceMajor = 0;
            _state.ActiveApPalaceSaveSlot = null;
            SaveLocked();
        }
    }

    public void RecordPendingTvBundle(int nextReceivedItemIndex, long itemId)
    {
        lock (_lock)
        {
            RequireNextReceivedItemIndex(nextReceivedItemIndex);
            _state.PendingTvBundleItemIds.Add(itemId);
            _state.PendingTvBundleContentIndices.Add(0);
            _state.NextReceivedItemIndex = nextReceivedItemIndex;
            SaveLocked();
        }
    }

    public void RemovePendingTvBundle(long itemId)
    {
        lock (_lock)
        {
            var index = _state.PendingTvBundleItemIds.IndexOf(itemId);
            if (index >= 0)
            {
                _state.ClaimedInventoryItemIds.Add(itemId);
                _state.PendingTvBundleItemIds.RemoveAt(index);
                _state.PendingTvBundleContentIndices.RemoveAt(index);
                _state.PendingTvBundleContentIndex = _state.PendingTvBundleContentIndices.FirstOrDefault();
                SaveLocked();
            }
        }
    }

    public bool PrioritizePendingInventoryReward(int index, long expectedItemId)
    {
        lock (_lock)
        {
            if (index < 0 || index >= _state.PendingTvBundleItemIds.Count ||
                _state.PendingTvBundleItemIds[index] != expectedItemId) return false;
            if (index == 0) return true;
            var cursor = _state.PendingTvBundleContentIndices[index];
            _state.PendingTvBundleItemIds.RemoveAt(index);
            _state.PendingTvBundleContentIndices.RemoveAt(index);
            _state.PendingTvBundleItemIds.Insert(0, expectedItemId);
            _state.PendingTvBundleContentIndices.Insert(0, cursor);
            _state.PendingTvBundleContentIndex = cursor;
            SaveLocked();
            return true;
        }
    }

    public void InitializeInventoryClaimHistory(IEnumerable<long> processedInventoryItems)
    {
        lock (_lock)
        {
            if (_state.InventoryClaimHistoryInitialized) return;
            var accounted = _state.PendingTvBundleItemIds.Concat(_state.ClaimedInventoryItemIds)
                .GroupBy(item => item).ToDictionary(group => group.Key, group => group.Count());
            var historical = new List<long>();
            foreach (var item in processedInventoryItems)
            {
                if (accounted.GetValueOrDefault(item) > 0) accounted[item]--;
                else historical.Add(item);
            }
            historical.AddRange(_state.ClaimedInventoryItemIds);
            _state.GameStartClaimIndex += historical.Count - _state.ClaimedInventoryItemIds.Count;
            if (_state.LastClaimAllHistoryIndex.HasValue)
                _state.LastClaimAllHistoryIndex += historical.Count - _state.ClaimedInventoryItemIds.Count;
            _state.ClaimedInventoryItemIds = historical;
            _state.InventoryClaimHistoryInitialized = true;
            SaveLocked();
        }
    }

    public void BeginGameSession(string sessionId)
    {
        lock (_lock)
        {
            if (_state.RescueGameSessionId == sessionId) return;
            _state.RescueGameSessionId = sessionId;
            _state.GameStartClaimIndex = _state.ClaimedInventoryItemIds.Count;
            SaveLocked();
        }
    }

    public int RescueClaimCount(RescueClaimScope scope)
    {
        lock (_lock) return RescueItemsLocked(scope).Count();
    }

    public void BeginClaimAll()
    {
        lock (_lock)
        {
            _state.LastClaimAllHistoryIndex = _state.ClaimedInventoryItemIds.Count;
            SaveLocked();
        }
    }

    private IEnumerable<long> RescueItemsLocked(RescueClaimScope scope) => scope switch
    {
        RescueClaimScope.Last => _state.ClaimedInventoryItemIds.Skip(_state.LastClaimAllHistoryIndex ?? 0),
        RescueClaimScope.SinceGameStart => _state.ClaimedInventoryItemIds.Skip(_state.GameStartClaimIndex),
        RescueClaimScope.All => _state.ClaimedInventoryItemIds,
        _ => throw new ArgumentOutOfRangeException(nameof(scope)),
    };

    public int QueueRescueClaims(RescueClaimScope scope)
    {
        lock (_lock)
        {
            if (_state.RescueInventoryRewards.Count > 0) return _state.RescueInventoryRewards.Count;
            _state.RescueInventoryRewards = RescueItemsLocked(scope)
                .Select(item => new RescueInventoryReward { ItemId = item }).ToList();
            if (_state.RescueInventoryRewards.Count > 0) SaveLocked();
            return _state.RescueInventoryRewards.Count;
        }
    }

    public int PendingRescueClaimCount
    {
        get { lock (_lock) return _state.RescueInventoryRewards.Count; }
    }

    public (long ItemId, int ContentIndex)? PendingRescueReward
    {
        get
        {
            lock (_lock) return _state.RescueInventoryRewards.FirstOrDefault() is { } reward
                ? (reward.ItemId, reward.ContentIndex) : null;
        }
    }

    public void AdvanceRescueReward(long itemId, int expectedContentIndex)
    {
        lock (_lock)
        {
            var reward = _state.RescueInventoryRewards.FirstOrDefault();
            if (reward is null || reward.ItemId != itemId || reward.ContentIndex != expectedContentIndex)
                throw new InvalidOperationException("Rescue reward changed during delivery.");
            reward.ContentIndex++;
            SaveLocked();
        }
    }

    public void CompleteRescueReward(long itemId)
    {
        lock (_lock)
        {
            if (_state.RescueInventoryRewards.FirstOrDefault()?.ItemId != itemId)
                throw new InvalidOperationException("Rescue reward changed during delivery.");
            _state.RescueInventoryRewards.RemoveAt(0);
            SaveLocked();
        }
    }

    public void MarkBootstrapPrepared(int version)
    {
        lock (_lock)
        {
            _state.BootstrapPreparationVersion = version;
            SaveLocked();
        }
    }

    /// <summary>Scopes all durable receive/check state to the actual AP room. Server address,
    /// slot, and catalog can remain identical across regenerated multiworlds, so they are not
    /// sufficient isolation on their own.</summary>
    public void BindSeed(string seedName)
    {
        lock (_lock)
        {
            if (string.Equals(_state.SeedName, seedName, StringComparison.Ordinal)) return;

            if (!string.IsNullOrEmpty(_state.SeedName))
                _log.Info($"AP room changed from '{_state.SeedName}' to '{seedName}'; clearing isolated client state.");
            else
                _log.Info($"Bound client state to AP room '{seedName}'.");

            var gameSessionId = _state.RescueGameSessionId;
            _state = new ClientState
            {
                ServerAddress = _serverAddress,
                SlotName = _slotName,
                CatalogIdentity = _catalogIdentity,
                SeedName = seedName,
                RescueGameSessionId = gameSessionId,
            };
            SaveLocked();
        }
    }

    public int AddPendingLocations(IEnumerable<long> locations)
    {
        lock (_lock)
        {
            var before = _state.PendingLocations.Count;
            _state.PendingLocations.UnionWith(locations);
            var added = _state.PendingLocations.Count - before;
            if (added > 0) SaveLocked();
            return added;
        }
    }

    public void RemovePendingLocations(IEnumerable<long> locations)
    {
        lock (_lock)
        {
            _state.PendingLocations.ExceptWith(locations);
            SaveLocked();
        }
    }

    public void RecordReceivedItem(int nextReceivedItemIndex)
    {
        lock (_lock)
        {
            RequireNextReceivedItemIndex(nextReceivedItemIndex);
            _state.NextReceivedItemIndex = nextReceivedItemIndex;
            SaveLocked();
        }
    }

    private void RequireNextReceivedItemIndex(int nextReceivedItemIndex)
    {
        if (nextReceivedItemIndex != _state.NextReceivedItemIndex + 1)
            throw new InvalidOperationException(
                $"Received-item index must advance from {_state.NextReceivedItemIndex} to {_state.NextReceivedItemIndex + 1}, not {nextReceivedItemIndex}.");
    }

    public void MarkGoalReported()
    {
        lock (_lock)
        {
            _state.GoalReported = true;
            SaveLocked();
        }
    }

    private ClientState LoadMatchingState()
    {
        try
        {
            if (File.Exists(_path))
            {
                var loaded = JsonSerializer.Deserialize<ClientState>(File.ReadAllText(_path));
                if (loaded is not null && loaded.FormatVersion is 15 or 16 or 17 or 18 &&
                    loaded.ServerAddress == _serverAddress && loaded.SlotName == _slotName &&
                    loaded.CatalogIdentity == _catalogIdentity)
                {
                    loaded.MementosChestsOpenedByPath ??= new int[9];
                    if (loaded.MementosChestsOpenedByPath.Length != 9)
                        loaded.MementosChestsOpenedByPath = new int[9];
                    loaded.PendingTvBundleItemIds ??= [];
                    loaded.PendingTvBundleContentIndices ??= [];
                    if (loaded.PendingTvBundleContentIndices.Count != loaded.PendingTvBundleItemIds.Count)
                    {
                        // Older clients only persisted the head's partial-bundle cursor.
                        loaded.PendingTvBundleContentIndices = Enumerable.Repeat(0, loaded.PendingTvBundleItemIds.Count).ToList();
                        if (loaded.PendingTvBundleContentIndices.Count > 0)
                            loaded.PendingTvBundleContentIndices[0] = loaded.PendingTvBundleContentIndex;
                    }
                    loaded.PartyLevelCreditsAppliedByMember ??= [];
                    loaded.PartyLevelPendingByMember ??= [];
                    loaded.PartyLevelAchievedFloorByMember ??= [];
                    loaded.ClaimedInventoryItemIds ??= [];
                    loaded.RescueInventoryRewards ??= [];
                    loaded.GameStartClaimIndex = Math.Clamp(loaded.GameStartClaimIndex, 0, loaded.ClaimedInventoryItemIds.Count);
                    if (loaded.LastClaimAllHistoryIndex.HasValue)
                        loaded.LastClaimAllHistoryIndex = Math.Clamp(loaded.LastClaimAllHistoryIndex.Value, 0, loaded.ClaimedInventoryItemIds.Count);
                    if (loaded.FormatVersion < 18)
                    {
                        loaded.FormatVersion = 18;
                        _log.Info("Migrated AP state to format 18 with persistent Claim All rescue checkpoints.");
                    }
                    _log.Info($"Loaded AP state from {_path}.");
                    return loaded;
                }

                _log.Info("State.json belongs to another server, slot, or world catalog; starting isolated state.");
            }
        }
        catch (Exception ex)
        {
            _log.Error($"Could not load State.json; starting clean. {ex.Message}");
        }

        return new ClientState
        {
            ServerAddress = _serverAddress,
            SlotName = _slotName,
            CatalogIdentity = _catalogIdentity,
        };
    }

    private void SaveLocked()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
        var temporaryPath = _path + ".tmp";
        File.WriteAllText(temporaryPath, JsonSerializer.Serialize(_state, new JsonSerializerOptions
        {
            WriteIndented = true,
        }));
        File.Move(temporaryPath, _path, true);
    }
}
