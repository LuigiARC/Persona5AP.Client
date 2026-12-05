using System.Globalization;

namespace P5RArchipelago;

internal static class ShopItemText
{
    public static string Description(string player, int flags) => (flags & 1) != 0
        ? $"This item is really important for {player}."
        : (flags & 2) != 0 ? $"This item is useful for {player}."
        : $"This is an item for {player}.";

    public static string Name(string name)
    {
        name = name.Replace('\r', ' ').Replace('\n', ' ');
        var elements = StringInfo.ParseCombiningCharacters(name);
        return elements.Length <= 30 ? name : name[..elements[27]] + "...";
    }
}
