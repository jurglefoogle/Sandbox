using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Terraform.Input;

namespace Terraform.UI;

/// <summary>
/// Bottom-center HUD strip showing all tools with the active one highlighted.
/// Each slot displays the hotkey and tool name; requires a loaded SpriteFont.
/// </summary>
public sealed class ToolPalette : IDisposable
{
    private readonly SpriteBatch _sb;
    private readonly SpriteFont  _font;
    private readonly Texture2D   _pixel;

    private static readonly string[] ToolNames   = { "Dig", "Water", "Sand", "Dirt", "Erase" };
    private static readonly string[] ToolHotkeys = { "[1]", "[2]",   "[3]",  "[4]",  "[5]"   };

    private static readonly Color[] ToolAccent =
    {
        new Color( 90,  65,  45),  // Dig   — earth brown
        new Color( 40,  90, 180),  // Water — blue
        new Color(190, 155,  80),  // Sand  — sandy
        new Color( 80,  55,  35),  // Dirt  — darker brown
        new Color( 75,  75,  75),  // Erase — grey
    };

    private const int SlotW   = 88;
    private const int SlotH   = 42;
    private const int SlotGap = 6;
    private const int MarginB = 14;

    public ToolPalette(GraphicsDevice gd, SpriteBatch sb, SpriteFont font)
    {
        _sb   = sb;
        _font = font;

        _pixel = new Texture2D(gd, 1, 1);
        _pixel.SetData(new[] { Color.White });
    }

    public void Draw(ToolType activeTool, Viewport vp)
    {
        int count  = ToolNames.Length;
        int totalW = count * SlotW + (count - 1) * SlotGap;
        int x0     = (vp.Width - totalW) / 2;
        int y0     = vp.Height - SlotH - MarginB;

        _sb.Begin();

        for (int i = 0; i < count; i++)
        {
            bool active = (int)activeTool == i;
            var  rect   = new Rectangle(x0 + i * (SlotW + SlotGap), y0, SlotW, SlotH);

            // Background — dark base, accent colour when active.
            Color bg = active
                ? ToolAccent[i]
                : new Color(18, 18, 22, 210);
            DrawRect(rect, bg);

            // Border — bright white when active, dim otherwise.
            Color border = active ? Color.White : new Color(70, 70, 75);
            DrawBorder(rect, border, 1);

            // Hotkey line (smaller, centered near top of slot).
            string hk    = ToolHotkeys[i];
            var    hkSz  = _font.MeasureString(hk);
            var    hkPos = new Vector2(rect.X + (SlotW - hkSz.X) * 0.5f, rect.Y + 4);
            Color  hkCol = active ? Color.White : new Color(130, 130, 130);
            DrawShadowedString(hk, hkPos, hkCol);

            // Name line (below hotkey).
            string nm    = ToolNames[i];
            var    nmSz  = _font.MeasureString(nm);
            var    nmPos = new Vector2(rect.X + (SlotW - nmSz.X) * 0.5f,
                                       hkPos.Y + _font.LineSpacing + 1);
            Color  nmCol = active ? Color.White : new Color(100, 100, 100);
            DrawShadowedString(nm, nmPos, nmCol);
        }

        _sb.End();
    }

    private void DrawShadowedString(string text, Vector2 pos, Color col)
    {
        _sb.DrawString(_font, text, pos + Vector2.One, Color.Black * 0.6f);
        _sb.DrawString(_font, text, pos, col);
    }

    private void DrawRect(Rectangle r, Color c) =>
        _sb.Draw(_pixel, r, c);

    private void DrawBorder(Rectangle r, Color c, int t)
    {
        _sb.Draw(_pixel, new Rectangle(r.X,            r.Y,             r.Width,  t),       c);
        _sb.Draw(_pixel, new Rectangle(r.X,            r.Bottom - t,    r.Width,  t),       c);
        _sb.Draw(_pixel, new Rectangle(r.X,            r.Y,             t,        r.Height), c);
        _sb.Draw(_pixel, new Rectangle(r.Right - t,    r.Y,             t,        r.Height), c);
    }

    public void Dispose() => _pixel.Dispose();
}
