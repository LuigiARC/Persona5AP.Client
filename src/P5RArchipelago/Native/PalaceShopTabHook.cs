using System.Runtime.InteropServices;
using System.Text;
using Reloaded.Hooks.Definitions;
using Reloaded.Hooks.Definitions.Enums;
using Reloaded.Hooks.Definitions.X64;
using IReloadedHooks = Reloaded.Hooks.ReloadedII.Interfaces.IReloadedHooks;

namespace P5RArchipelago.Native;

internal sealed unsafe class PalaceShopTabHook : IDisposable
{
    private const float HeaderX = 20, HeaderY = 88, HeaderWidth = 230, HeaderHeight = 48;
    private const float FooterX = 20, FooterY = 650, FooterWidth = 410, FooterHeight = 54;
    [Function(CallingConventions.Microsoft)] private delegate long ShopUpdate(IntPtr task);
    [Function(CallingConventions.Microsoft)] private delegate void BuildStock(IntPtr shop);
    [Function(CallingConventions.Microsoft)] private delegate void ShopDraw(IntPtr argument, IntPtr draw);
    [Function(CallingConventions.Microsoft)] private delegate ulong ReadAction(IntPtr query, int controller, ushort mask);
    [Function(CallingConventions.Microsoft)] private delegate int DrawText(float x, float y, float z,
        uint color, float scale, byte unused6, byte unused7, byte* text, int unused9, int unused10);
    [Function(CallingConventions.Microsoft)] private delegate void DrawQuad(float x, float y, float z,
        float* quad, byte red, byte green, byte blue, byte alpha, float scale, float rotation);

    private readonly IHook<ShopUpdate> _update;
    private readonly IHook<BuildStock> _stock;
    private readonly IHook<ShopDraw> _draw;
    private readonly IAsmHook? _descriptionBranch;
    private readonly GCHandle _descriptionMode;
    private readonly ReadAction _readAction;
    private readonly IntPtr _repeatQuery;
    private readonly IntPtr _mousePosition;
    private readonly IntPtr _mouseButtons;
    private readonly IntPtr _screenSize;
    private readonly IntPtr _fontSize;
    private readonly DrawText _drawText;
    private readonly DrawQuad _drawQuad;
    private readonly Func<bool> _active;
    private readonly Func<PalaceShopTabView?> _view;
    private readonly Func<int> _rowCount;
    private readonly Action<int, int> _change;
    private readonly Log _log;
    private readonly Dictionary<string, GCHandle> _text = [];
    private IntPtr _task;
    private bool _pending;
    private int _tierDelta, _pageDelta;
    private bool _mouseDown;
    private int _hover;

    public PalaceShopTabHook(IReloadedHooks hooks, AddressScanner scanner, Func<bool> active,
        Func<PalaceShopTabView?> view, Func<int> rowCount, Action<int, int> change, Log log)
    {
        _active = active; _view = view; _rowCount = rowCount; _change = change; _log = log;
        var update = scanner.FindUnique("PublicShopUpdate",
            "48 89 5C 24 08 48 89 6C 24 10 48 89 74 24 18 57 41 54 41 55 41 56 41 57 48 83 EC 60 48 8B 59 48 48 8B F1");
        var stock = scanner.FindUnique("PublicShopBuildStock",
            "48 89 5C 24 10 48 89 6C 24 18 56 44 0F B7 99 C6 00 00 00 33 ED 48 8B 1D");
        var draw = scanner.FindUnique("PublicShopDraw",
            "48 8B C4 48 89 58 08 55 56 57 41 54 41 55 41 56 41 57 48 8D A8 D8 FE FF FF 48 81 EC F0 01 00 00");
        var input = scanner.FindUnique("PublicShopDirectionalInput",
            "33 D2 48 8D 0D 1C DE 48 00 44 8D 42 10 E8 ?? ?? ?? ?? 84 C0 74 0F");
        _repeatQuery = AddressScanner.ResolveRipRelative(input + 2, 3, 7);
        _readAction = hooks.CreateWrapper<ReadAction>(input + 18 + Marshal.ReadInt32(input + 14), out _);
        var mousePosition = scanner.FindUnique("ShopMousePosition",
            "0F BF 05 87 CA DF 00 74 03 41 8B C7 98 66 0F 6E C0 0F 5B C0 F3 0F 5E C7");
        _mousePosition = AddressScanner.ResolveRipRelative(mousePosition, 3, 7);
        var mouseButtons = scanner.FindUnique("ShopMouseButtons",
            "66 0F 44 35 FA C8 DF 00 40 0F B6 DE 40 D0 EE 80 E3 01 40 80 E6 01");
        _mouseButtons = AddressScanner.ResolveRipRelative(mouseButtons, 4, 8);
        var screenSize = scanner.FindUnique("ShopMouseScreenSize", "8B 05 2A D6 38 02 C3 CC");
        _screenSize = AddressScanner.ResolveRipRelative(screenSize, 2, 6);
        var fontSize = scanner.FindUnique("PublicShopTextSize",
            "C7 05 62 80 4E 01 28 00 00 00 41 0F 28 CB C7 44 24 40 0A 00 00 00");
        _fontSize = AddressScanner.ResolveRipRelative(fontSize, 2, 10);
        _drawText = hooks.CreateWrapper<DrawText>(scanner.FindUnique("DrawPlainText.ShopTabs",
            "48 83 EC 68 83 3D 21 85 3A 01 01 0F 28 D8 F3 0F 10 05"), out _);
        _drawQuad = hooks.CreateWrapper<DrawQuad>(scanner.FindUnique("DrawNativeShopTabPanel",
            "48 8B C4 53 48 81 EC E0 00 00 00 F3 0F 10 9C 24 38 01 00 00 49 8B D9 F3 0F 59 1D"), out _);
        var description = scanner.FindUnique("PublicShopDescriptionKind",
            "0F B6 8C D6 7C 05 00 00 8D 41 01 3C 01 0F 86 A2 00 00 00 80 F9 9D");
        _stock = hooks.CreateHook<BuildStock>(BuildStockImpl, stock);
        _update = hooks.CreateHook<ShopUpdate>(Update, update);
        _draw = hooks.CreateHook<ShopDraw>(Draw, draw);
        _descriptionMode = GCHandle.Alloc(new byte[1], GCHandleType.Pinned);
        try
        {
            _descriptionBranch = hooks.CreateAsmHook(new[]
            {
                "use64", "pushfq", "push rax",
                $"mov rax, 0x{_descriptionMode.AddrOfPinnedObject():X}",
                "cmp byte [rax], 0", "je native_description", "mov ecx, 2",
                "native_description:", "pop rax", "popfq"
            }, description.ToInt64(), AsmHookBehaviour.ExecuteAfter, 8);
            _descriptionBranch.Activate(); _stock.Activate(); _update.Activate(); _draw.Activate();
        }
        catch
        {
            _draw.Disable(); _update.Disable(); _stock.Disable(); _descriptionBranch?.Disable();
            _descriptionMode.Free();
            throw;
        }
        log.Info("Palace shop tabs prepared with native directional input, shop transitions and rendering.");
    }

    private bool IsShop(IntPtr shop) => _active() && shop != IntPtr.Zero && Marshal.ReadInt16(shop + 0xC6) == 11;

    private long Update(IntPtr task)
    {
        var shop = task == IntPtr.Zero ? IntPtr.Zero : Marshal.ReadIntPtr(task + 0x48);
        if (!IsShop(shop))
        {
            _task = IntPtr.Zero; _pending = false;
            return _update.OriginalFunction(task);
        }
        if (_task != task) { _task = task; _pending = false; }
        try
        {
            var mouseDown = (Marshal.ReadInt16(_mouseButtons) & 1) != 0;
            var clicked = mouseDown && !_mouseDown;
            _mouseDown = mouseDown;
            _hover = HitArrow();
            var phase = Marshal.ReadInt32(shop + 8);
            var state = Marshal.ReadByte(shop + 0xC8);
            if (_pending && phase == 3 && state == 5)
            {
                _change(_tierDelta, _pageDelta);
                _pending = false;
                Marshal.WriteByte(shop + 0xC8, 1);
            }
            else if (!_pending && phase == 3 && state == 3 && Marshal.ReadInt32(shop + 0xC) is 0 or 7)
            {
                var view = _view();
                var tier = Pressed(0x80) ? -1 : Pressed(0x20) ? 1 : 0;
                var page = tier == 0 ? Pressed(0x400) ? -1 : Pressed(0x800) ? 1 : 0 : 0;
                if (clicked && _hover != 0)
                {
                    tier = Math.Abs(_hover) == 1 ? _hover : 0;
                    page = Math.Abs(_hover) == 2 ? _hover / 2 : 0;
                }
                if (view is not null &&
                    (tier != 0 && view.TierCount > 1 || page != 0 && view.PageCount > 1 && view.Tier <= view.UnlockedTiers))
                {
                    var child = Marshal.ReadIntPtr(shop);
                    var draw = child == IntPtr.Zero ? IntPtr.Zero : Marshal.ReadIntPtr(child + 0x48);
                    if (draw != IntPtr.Zero && Marshal.ReadByte(draw + 2) == 4)
                    {
                        _tierDelta = tier; _pageDelta = page; _pending = true;
                        Marshal.WriteInt32(shop + 0x14BC, BitConverter.SingleToInt32Bits(7f));
                        Marshal.WriteInt16(shop + 0x1472, 5);
                        Marshal.WriteInt32(shop + 0x14B8, 0);
                        Marshal.WriteInt16(draw, (short)(Marshal.ReadInt16(draw) | 2));
                        Marshal.WriteByte(shop + 0xC8, 4);
                        _log.Info($"Shop navigation requested: Palace {tier:+0;-0;0}, page {page:+0;-0;0}.");
                    }
                }
            }
        }
        catch (Exception ex)
        {
            if (_pending && Marshal.ReadByte(shop + 0xC8) == 5) Marshal.WriteByte(shop + 0xC8, 1);
            _pending = false;
            _log.Error($"Palace shop tab change failed: {ex.Message}");
        }
        return _update.OriginalFunction(task);
    }

    private bool Pressed(ushort mask) => (_readAction(_repeatQuery, 0, mask) & 0xFF) != 0;

    private int HitArrow()
    {
        var width = Marshal.ReadInt32(_screenSize);
        var height = Marshal.ReadInt32(_screenSize + 4);
        if (width <= 0 || height <= 0) return 0;
        var x = Marshal.ReadInt16(_mousePosition) * 1280f / width;
        var y = Marshal.ReadInt16(_mousePosition + 4) * 720f / height;
        if (y >= HeaderY && y <= HeaderY + HeaderHeight)
        {
            if (x >= HeaderX && x <= HeaderX + 48) return -1;
            if (x >= HeaderX + HeaderWidth - 48 && x <= HeaderX + HeaderWidth) return 1;
        }
        var view = _view();
        if (view is { PageCount: > 1 } && view.Tier <= view.UnlockedTiers && y >= FooterY && y <= FooterY + 28)
        {
            if (x >= FooterX && x <= FooterX + 40) return -2;
            if (x >= FooterX + FooterWidth - 40 && x <= FooterX + FooterWidth) return 2;
        }
        return 0;
    }

    private void BuildStockImpl(IntPtr shop)
    {
        _stock.OriginalFunction(shop);
        if (!IsShop(shop)) return;
        try
        {
            var count = Math.Clamp(_rowCount(), 0, 23);
            if (Marshal.ReadInt32(shop + 0x17C8) != 24 || Marshal.ReadInt16(shop + 0x57C + 23 * 40 + 2) != 0x28)
            {
                _log.Error("Palace layout did not match");
                return;
            }
            Marshal.WriteInt32(shop + 0x17C8, Math.Max(1, count));
        }
        catch (Exception ex) { _log.Error($"shop refresh failed: {ex.Message}"); }
    }

    private void Draw(IntPtr argument, IntPtr draw)
    {
        if (!_active() || draw == IntPtr.Zero)
        {
            _draw.OriginalFunction(argument, draw);
            return;
        }
        var titleVisible = Marshal.ReadByte(draw + 0x864);
        Marshal.WriteByte(draw + 0x864, 0);
        Marshal.WriteByte(_descriptionMode.AddrOfPinnedObject(), 1);
        try { _draw.OriginalFunction(argument, draw); }
        finally
        {
            Marshal.WriteByte(_descriptionMode.AddrOfPinnedObject(), 0);
            Marshal.WriteByte(draw + 0x864, titleVisible);
        }
        var view = _view();
        //painful formatting :C
        if (view is null || Marshal.ReadByte(draw + 2) != 4) return;
        Panel(HeaderX + 3, HeaderY + 4, HeaderWidth, HeaderHeight, 0, 0x000000FF);
        Panel(HeaderX, HeaderY, HeaderWidth, HeaderHeight, 0, 0xFFFFFFFF);
        Panel(HeaderX + 5, HeaderY + 5, HeaderWidth - 10, HeaderHeight - 10, 0, 0xE60030FF);
        var name = PalaceShopTiers.Names[view.Tier - 1];
        MenuText(HeaderX + HeaderWidth / 2, HeaderY + 12, 0xFFFFFFFF, 36, name, 8);
        if (view.TierCount > 1)
        {
            MenuText(HeaderX + 22, HeaderY + 13, _hover == -1 ? 0x000000FF : 0xFFFFFFFF, 30, "<", 8);
            MenuText(HeaderX + HeaderWidth - 22, HeaderY + 13, _hover == 1 ? 0x000000FF : 0xFFFFFFFF, 30, ">", 8);
        }
        Panel(FooterX, FooterY, FooterWidth, FooterHeight, 0, 0x000000D8);
        var status = view.Tier > view.UnlockedTiers
            ? $"LOCKED - Palace Access {view.Tier}"
            : $"Page {view.Page + 1}/{view.PageCount}    {view.Remaining} remaining";
        MenuText(FooterX + 44, FooterY + 8, 0xFFFFFFFF, 24, status);
        MenuText(FooterX + 12, FooterY + 32, 0xFFFFFFFF, 20,
            view.PageCount > 1 && view.Tier <= view.UnlockedTiers ? "A / D: Palace    Q / E: Page" : "A / D: Palace");
        if (view.PageCount > 1 && view.Tier <= view.UnlockedTiers)
        {
            MenuText(FooterX + 12, FooterY + 7, _hover == -2 ? 0xFF0033FF : 0xFFFFFFFF, 24, "<");
            MenuText(FooterX + FooterWidth - 26, FooterY + 7, _hover == 2 ? 0xFF0033FF : 0xFFFFFFFF, 24, ">");
        }
    }

    private int MenuText(float x, float y, uint color, int size, string text, int alignment = 0)
    {
        var previous = Marshal.ReadInt32(_fontSize);
        Marshal.WriteInt32(_fontSize, size);
        try { return _drawText(x, y, 0, color, 0, 0, 0, Text(text), alignment, 0); }
        finally { Marshal.WriteInt32(_fontSize, previous); }
    }

    private void Panel(float x, float y, float width, float height, float slant, uint color)
    {
        var skew = slant == 0 ? 0 : 4;
        var quad = stackalloc float[8] { 0, slant, skew, height, width - skew, 0, width, height - slant };
        _drawQuad(x, y, 0, quad, (byte)(color >> 24), (byte)(color >> 16),
            (byte)(color >> 8), (byte)color, 1, 0);
    }

    private byte* Text(string text)
    {
        if (!_text.TryGetValue(text, out var handle))
        {
            var bytes = Encoding.UTF8.GetBytes(text);
            var padded = new byte[(bytes.Length + 4) & ~3];
            bytes.CopyTo(padded, 0);
            handle = GCHandle.Alloc(padded, GCHandleType.Pinned);
            _text[text] = handle;
        }
        return (byte*)handle.AddrOfPinnedObject();
    }

    public void Dispose()
    {
        _draw.Disable(); _update.Disable(); _stock.Disable();
        _descriptionBranch?.Disable();
        if (_descriptionMode.IsAllocated) _descriptionMode.Free();
        foreach (var handle in _text.Values) if (handle.IsAllocated) handle.Free();
        _text.Clear();
    }
}
