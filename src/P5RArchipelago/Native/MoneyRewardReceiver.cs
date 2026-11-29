using System.Runtime.InteropServices;

namespace P5RArchipelago.Native;

internal sealed class MoneyRewardReceiver
{
    internal const string Pattern = "48 83 EC 28 33 C9 E8 ?? ?? ?? ?? 03 05 ?? ?? ?? ?? 79 04 33 C0 EB 0A B9 7F 96 98 00 3B C1 0F 4F C1";
    private readonly IntPtr _balance;
    private readonly Log _log;

    public MoneyRewardReceiver(AddressScanner scanner, Log log)
    {
        _log = log;
        var add = scanner.FindUnique("ADD_PC_MONEY.Reward", Pattern);
        _balance = AddressScanner.ResolveRipRelative(add + 0x0B, 2, 6);
        if (Marshal.ReadByte(add + 0x28) != 0x89 || Marshal.ReadByte(add + 0x29) != 0x05 ||
            AddressScanner.ResolveRipRelative(add + 0x28, 2, 6) != _balance)
            throw new InvalidOperationException("Native money read and write addresses do not match.");
    }

    internal static int NextBalance(int current, int amount) =>
        (int)Math.Clamp((long)current + amount, 0, 9_999_999);

    public bool Grant(int amount)
    {
        var current = Marshal.ReadInt32(_balance);
        if (amount <= 0 || current is < 0 or > 9_999_999) return false;
        var next = NextBalance(current, amount);
        Marshal.WriteInt32(_balance, next);
        var actual = Marshal.ReadInt32(_balance);
        if (actual != next) return false;
        _log.Info($"Granted AP money: {actual - current:N0} yen ({current:N0} -> {actual:N0}).");
        return true;
    }
}
