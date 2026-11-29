namespace P5RArchipelago;

internal static class PartyRecruitPolicy
{
    public static bool? FlagAvailability(uint flag, Func<long, bool> received)
    {
        var index = flag >= 0x40000000 && flag < 0x40000200
            ? flag - 0x40000000 : flag >= 11776 && flag < 12288 ? flag - 11776 : uint.MaxValue;
        if (index >= 196 && index <= 204) index -= 148;
        if (index >= 48 && index <= 50) return true;
        return index >= 51 && index <= 56 ? received(0x50521010L + index - 51) : null;
    }

    public static bool? MemberAvailability(int member, Func<long, bool> received) =>
        member >= 2 && member <= 4 ? true :
        member >= 5 && member <= 10 ? received(0x50521010L + member - 5) : null;
}
