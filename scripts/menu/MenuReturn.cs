using Godot;

namespace DeadIron;

/// <summary>
/// Back to the start menu from the game: hold Esc (desktop) or the left controller's menu button
/// (headset) for a second. Held, so a tap (Esc lets the mouse go) never throws you out.
/// </summary>
public partial class MenuReturn : Node
{
    public Player Player;
    const float HoldFor = 1.0f;
    float _held, _trip;

    public override void _Process(double delta)
    {
        bool down = Input.IsKeyPressed(Key.Escape);
        if (Player != null && Player.Xr && Player.Left != null && Player.Left.IsButtonPressed("menu_button")) down = true;
        _held = down ? _held + (float)delta : 0;
        if (GameStart.RoundTrip) { _trip += (float)delta; if (_trip > 4 && _trip < 100) { GD.Print($"ROUND TRIP in the game on {GameStart.MapId} ({GameStart.Place}), going back"); _held = HoldFor; _trip = 100; } }
        if (_held < HoldFor) return;
        _held = float.MinValue;
        Input.MouseMode = Input.MouseModeEnum.Visible;
        GetTree().ChangeSceneToFile(StartMenu.ScenePath);
    }
}
