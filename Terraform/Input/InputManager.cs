using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Input;

namespace Terraform.Input;

/// <summary>
/// Raw input snapshot for one frame. Immutable after polling.
/// </summary>
public sealed class InputSnapshot
{
    public MouseState    Mouse     { get; init; }
    public KeyboardState Keyboard  { get; init; }
    public MouseState    PrevMouse { get; init; }
    public KeyboardState PrevKeyboard { get; init; }

    // Derived helpers.
    public bool LeftDown    => Mouse.LeftButton  == ButtonState.Pressed;
    public bool LeftPressed => Mouse.LeftButton  == ButtonState.Pressed && PrevMouse.LeftButton  == ButtonState.Released;
    public bool LeftReleased=> Mouse.LeftButton  == ButtonState.Released && PrevMouse.LeftButton == ButtonState.Pressed;

    public bool RightDown   => Mouse.RightButton == ButtonState.Pressed;
    public bool MiddleDown  => Mouse.MiddleButton == ButtonState.Pressed;

    public Point MousePos   => Mouse.Position;
    public Point MouseDelta => new(Mouse.X - PrevMouse.X, Mouse.Y - PrevMouse.Y);
    public int   ScrollDelta => Mouse.ScrollWheelValue - PrevMouse.ScrollWheelValue;

    public bool KeyPressed(Keys k) =>
        Keyboard.IsKeyDown(k) && !PrevKeyboard.IsKeyDown(k);

    public bool KeyDown(Keys k) => Keyboard.IsKeyDown(k);
}

/// <summary>
/// Polls input devices and maintains current/previous-frame snapshots.
/// Emits high-level intents; other systems consume the snapshot.
/// </summary>
public sealed class InputManager
{
    private MouseState    _prevMouse;
    private KeyboardState _prevKeyboard;

    public InputSnapshot? Current { get; private set; }

    public void Poll()
    {
        var mouse = Mouse.GetState();
        var kb    = Keyboard.GetState();

        Current = new InputSnapshot
        {
            Mouse        = mouse,
            Keyboard     = kb,
            PrevMouse    = _prevMouse,
            PrevKeyboard = _prevKeyboard,
        };

        _prevMouse    = mouse;
        _prevKeyboard = kb;
    }
}
