using Archipelago.MultiClient.Net;
using Archipelago.MultiClient.Net.Enums;
using Archipelago.MultiClient.Net.Helpers;
using Archipelago.MultiClient.Net.Models;

const string game = "Persona 5 Royal (luigiarc)";
const string slot = "Joker";
const long armoryLocationId = 0x5052_0001;
const long yaldabaothClearLocationId = 0x5052_0188;
const long victoryId = 0x5052_1003;

var address = args.Length > 0 ? args[0] : "localhost:38281";
var session = ArchipelagoSessionFactory.CreateSession(address);
var victoryReceived = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

void InspectItems()
{
    foreach (var item in session.Items.AllItemsReceived)
    {
        if (item.ItemId == victoryId && victoryReceived.TrySetResult())
            Console.WriteLine($"Received {item.ItemName} (0x{item.ItemId:X}) from {item.Player.Alias}.");
    }
}

session.Items.ItemReceived += (ReceivedItemsHelper helper) =>
{
    helper.DequeueItem();
    InspectItems();
};

await session.ConnectAsync();
var login = await session.LoginAsync(game, slot, ItemsHandlingFlags.AllItems,
    version: new Version(0, 6, 8), tags: null, uuid: null, password: null, requestSlotData: true);
if (!login.Successful)
{
    var failure = (LoginFailure)login;
    throw new InvalidOperationException("Login failed: " + string.Join("; ", failure.Errors));
}

var successful = (LoginSuccessful)login;
if (Convert.ToInt32(successful.SlotData["client_version"]) != 20 ||
    Convert.ToInt32(successful.SlotData["xp_multiplier"]) != 1 ||
    Convert.ToInt32(successful.SlotData["money_multiplier"]) != 1 ||
    Convert.ToInt32(successful.SlotData["item_multiplier"]) != 1 ||
    Convert.ToInt32(successful.SlotData["chest_count"]) != 155 ||
    Convert.ToInt32(successful.SlotData["palace_clear_count"]) != 9 ||
    Convert.ToInt32(successful.SlotData["calling_card_count"]) != 9 ||
    Convert.ToInt32(successful.SlotData["confidant_ability_count"]) != 157 ||
    Convert.ToInt32(successful.SlotData["shop_item_count"]) != 80 ||
    !Convert.ToBoolean(successful.SlotData["grant_confidant_abilities"]) ||
    Convert.ToInt32(successful.SlotData["persona_check_count"]) != 0 ||
    Convert.ToBoolean(successful.SlotData["compendium_sanity"]) ||
    Convert.ToInt32(successful.SlotData["mementos_chests_per_path"]) != 5 ||
    Convert.ToInt32(successful.SlotData["mementos_path_count"]) != 9 ||
    Convert.ToInt32(successful.SlotData["mementos_chests_per_path_max"]) != 100 ||
    Convert.ToInt32(successful.SlotData["total_location_count"]) != 265 ||
    !Convert.ToBoolean(successful.SlotData["death_link"]) ||
    Convert.ToInt32(successful.SlotData["death_link_damage_percent"]) != 30)
    throw new InvalidOperationException("Server slot data is not the expected 265-location default test world.");
if (Convert.ToString(successful.SlotData["goal_name"]) != "yaldabaoth")
    throw new InvalidOperationException("Smoke seed must use the default goal_palaces: [yaldabaoth].");
Console.WriteLine("Connected. Default seed exposes 265 locations, with Compendium Sanity off and 5 checks in each of 7 chest-bearing Mementos Paths.");
var activeIds = Newtonsoft.Json.Linq.JArray.FromObject(successful.SlotData["active_location_ids"]).ToObject<long[]>()!;
if (activeIds.Length != 265 || !activeIds.ToHashSet().SetEquals(session.Locations.AllLocations) ||
    activeIds.Contains(0x50520187) || activeIds.Contains(0x505265A0))
    throw new InvalidOperationException("Active locations dont match goal cutoff.");
var allScouted = await session.Locations.ScoutLocationsAsync(activeIds);
if (allScouted.Count != activeIds.Length)
    throw new InvalidOperationException("Unable to scout every enabled location.");
const long shopFirstId = 0x50520C00;
var scout = await session.Locations.ScoutLocationsAsync([armoryLocationId, yaldabaothClearLocationId, shopFirstId]);
if (scout[shopFirstId].LocationName != "Shop Item #1")
    throw new InvalidOperationException("Numbered shop location identity is incorrect.");
Console.WriteLine($"Shop scout: {scout[shopFirstId].LocationName} -> {scout[shopFirstId].ItemName} ({scout[shopFirstId].Flags}).");
Console.WriteLine($"Scout: {scout[armoryLocationId].LocationName} -> {scout[armoryLocationId].ItemName}.");
Console.WriteLine($"Scout: {scout[yaldabaothClearLocationId].LocationName} -> {scout[yaldabaothClearLocationId].ItemName}.");

InspectItems();
await session.Locations.CompleteLocationChecksAsync(armoryLocationId);
Console.WriteLine("Randomized Armory chest check sent.");
if (!victoryReceived.Task.IsCompleted)
{
    await session.Locations.CompleteLocationChecksAsync(yaldabaothClearLocationId);
    Console.WriteLine("Yaldabaoth boss-clear check sent.");
}

await victoryReceived.Task.WaitAsync(TimeSpan.FromSeconds(10));
session.SetGoalAchieved();
Console.WriteLine("Protocol smoke test passed; Yaldabaoth Victory received and goal status sent.");
await session.Socket.DisconnectAsync();
