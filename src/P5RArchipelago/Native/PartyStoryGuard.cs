using Reloaded.Hooks.Definitions;
using Reloaded.Hooks.Definitions.X64;
using IReloadedHooks = Reloaded.Hooks.ReloadedII.Interfaces.IReloadedHooks;

namespace P5RArchipelago.Native;

internal sealed class PartyStoryGuard : IDisposable
{
    internal const string BitOffPattern = "40 53 48 83 EC 20 31 C9 E8 ?? ?? ?? ?? 31 C9 89 C3 E8";
    internal const string PartyInPattern = "48 83 EC 28 33 C9 E8 ?? ?? ?? ?? 4C 8D 05 ?? ?? ?? ?? 44 8B C8 49 8B C8";
    private const string ArgumentPattern = "4C 8B 05 ?? ?? ?? ?? 41 8B 50 ?? 29 CA";

    [Function(CallingConventions.Microsoft)]
    private delegate uint FlowFunction();

    [Function(CallingConventions.Microsoft)]
    private delegate int GetArgument(byte index);

    private readonly IHook<FlowFunction> _bitOff;
    private readonly IHook<FlowFunction> _partyIn;
    private readonly GetArgument _argument;
    private readonly Func<bool> _active;
    private readonly Func<long, bool> _received;
    private readonly Log _log;

    public PartyStoryGuard(IReloadedHooks hooks, AddressScanner scanner, Func<bool> active,
        Func<long, bool> received, Log log)
    {
        _active = active;
        _received = received;
        _log = log;
        var bitOff = scanner.FindUnique("BIT_OFF.PartyStory", BitOffPattern);
        var partyIn = scanner.FindUnique("PARTY_IN.PartyStory", PartyInPattern);
        _argument = hooks.CreateWrapper<GetArgument>(scanner.FindUnique("PartyStory.Argument", ArgumentPattern), out _);
        _bitOff = hooks.CreateHook<FlowFunction>(BitOff, bitOff);
        _partyIn = hooks.CreateHook<FlowFunction>(PartyIn, partyIn);
        _bitOff.Activate();
        _partyIn.Activate();
    }

    public bool MayEnableFlag(uint flag) =>
        !_active() || PartyRecruitPolicy.FlagAvailability(flag, _received) != false;

    private uint BitOff()
    {
        try
        {
            if (_active() && PartyRecruitPolicy.FlagAvailability(unchecked((uint)_argument(0)), _received) == true)
                return 1;
        }
        catch (Exception ex) { _log.Error($"Party removal guard deferred: {ex.Message}"); }
        return _bitOff.OriginalFunction();
    }

    private uint PartyIn()
    {
        try
        {
            if (_active() && PartyRecruitPolicy.MemberAvailability(_argument(0), _received) == false)
                return 1;
        }
        catch (Exception ex) { _log.Error($"Party recruitment guard deferred: {ex.Message}"); }
        return _partyIn.OriginalFunction();
    }

    public void Dispose()
    {
        _partyIn.Disable();
        _bitOff.Disable();
    }
}
