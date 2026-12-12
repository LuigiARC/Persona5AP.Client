using System.Runtime.InteropServices;
using Reloaded.Hooks.Definitions;
using Reloaded.Hooks.Definitions.Enums;
using Reloaded.Hooks.Definitions.X64;
using IReloadedHooks = Reloaded.Hooks.ReloadedII.Interfaces.IReloadedHooks;

namespace P5RArchipelago.Native;

internal sealed class TogoPartyListHook : IDisposable
{
    internal const string DrawPattern = "48 8B C4 55 56 57 41 55 41 56 48 8D 68 B8 48 81 EC 20 01 00 00 0F 29 70 B8 4C 8B EA 44 0F 29 48 88";
    internal const string RowPattern = "84 DB 0F 84 ?? ?? ?? ?? 48 8B 4C 24 70 48 8B 44 24 78 4C 89 54 24 68";

    [Function(CallingConventions.Microsoft)]
    private delegate void Draw(IntPtr menu, IntPtr battle);

    private readonly IHook<Draw> _draw;
    private readonly IAsmHook _row;
    private readonly GCHandle _mask;
    private readonly Func<bool> _active;
    private readonly Func<long, bool> _received;
    private readonly Log _log;

    public TogoPartyListHook(IReloadedHooks hooks, AddressScanner scanner, Func<bool> active,
        Func<long, bool> received, Log log)
    {
        _active = active;
        _received = received;
        _log = log;
        var draw = scanner.FindUnique("TogoPartyList.Draw", DrawPattern);
        var row = scanner.FindUnique("TogoPartyList.Row", RowPattern);
        _mask = GCHandle.Alloc(new int[1], GCHandleType.Pinned);
        _draw = hooks.CreateHook<Draw>(DrawImpl, draw);
        _row = hooks.CreateAsmHook(RowFilter(_mask.AddrOfPinnedObject()), row.ToInt64(), AsmHookBehaviour.ExecuteFirst, 8);
        try
        {
            _row.Activate();
            _draw.Activate();
        }
        catch
        {
            _draw.Disable();
            _row.Disable();
            _mask.Free();
            throw;
        }
    }

    internal static int AllowedMembers(Func<long, bool> received)
    {
        var mask = int.MinValue;
        for (var member = 2; member <= 10; member++)
            if (PartyRecruitPolicy.MemberAvailability(member, received) == true)
                mask |= 1 << member;
        return mask;
    }

    internal static string[] RowFilter(IntPtr mask) =>
    [
        "use64", "push rax", $"mov rax, 0x{mask.ToInt64():X}",
        "test dword [rax], 0x80000000", "jz keep_party_row", "test bl, bl", "jnz keep_party_row",
        "mov rax, [rbp-0x80]", "test rax, rax", "jz keep_party_row",
        "mov rax, [rax+0x30]", "test rax, rax", "jz keep_party_row",
        "mov rax, [rax+0x10]", "test rax, rax", "jz keep_party_row",
        "cmp word [rax+4], 1", "jne keep_party_row", "mov eax, [rax+8]",
        "cmp eax, 2", "jb keep_party_row", "cmp eax, 10", "ja keep_party_row",
        "push rcx", "mov ecx, eax", $"mov rax, 0x{mask.ToInt64():X}", "bt dword [rax], ecx",
        "pop rcx", "jc keep_party_row", "mov bl, 1", "keep_party_row:", "pop rax"
    ];

    private void DrawImpl(IntPtr menu, IntPtr battle)
    {
        var mask = 0;
        try { if (_active()) mask = AllowedMembers(_received); }
        catch (Exception ex) { _log.Error($"Togo handling error: {ex.Message}"); }
        Marshal.WriteInt32(_mask.AddrOfPinnedObject(), mask);
        try { _draw.OriginalFunction(menu, battle); }
        finally { Marshal.WriteInt32(_mask.AddrOfPinnedObject(), 0); }
    }

    public void Dispose()
    {
        _draw.Disable();
        _row.Disable();
        _mask.Free();
    }
}
