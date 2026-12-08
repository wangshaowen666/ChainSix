using System.Collections.Generic;
using UnityEngine.InputSystem;

/// <summary>本地双人键盘：P0 A/D、Q/E、空格；P1 方向键、U/O、下。</summary>
public class SlKeyboardInput : ISlInputSource
{
    private readonly int _playerIndex;

    public SlKeyboardInput(int playerIndex)
    {
        _playerIndex = playerIndex;
    }

    public void Collect(List<SlInput> pending)
    {
        var keyboard = Keyboard.current;
        if (keyboard == null)
            return;

        if (keyboard[_playerIndex == 0 ? Key.E : Key.O].wasPressedThisFrame)
            pending.Add(new SlInput { PlayerIndex = _playerIndex, OpType = SlOp.RotateCW });
        if (keyboard[_playerIndex == 0 ? Key.Q : Key.U].wasPressedThisFrame)
            pending.Add(new SlInput { PlayerIndex = _playerIndex, OpType = SlOp.RotateCCW });
        if (keyboard[_playerIndex == 0 ? Key.A : Key.LeftArrow].wasPressedThisFrame)
            pending.Add(new SlInput { PlayerIndex = _playerIndex, OpType = SlOp.MoveLeft });
        if (keyboard[_playerIndex == 0 ? Key.D : Key.RightArrow].wasPressedThisFrame)
            pending.Add(new SlInput { PlayerIndex = _playerIndex, OpType = SlOp.MoveRight });
        if (keyboard[_playerIndex == 0 ? Key.Space : Key.DownArrow].wasPressedThisFrame)
            pending.Add(new SlInput { PlayerIndex = _playerIndex, OpType = SlOp.FastDrop });
    }

    public void CollectHeld(List<SlInput> pending)
    {
        var keyboard = Keyboard.current;
        if (keyboard == null)
            return;

        if (keyboard[_playerIndex == 0 ? Key.A : Key.LeftArrow].isPressed)
            pending.Add(new SlInput { PlayerIndex = _playerIndex, OpType = SlOp.MoveLeft });
        if (keyboard[_playerIndex == 0 ? Key.D : Key.RightArrow].isPressed)
            pending.Add(new SlInput { PlayerIndex = _playerIndex, OpType = SlOp.MoveRight });
        if (keyboard[_playerIndex == 0 ? Key.Space : Key.DownArrow].isPressed)
            pending.Add(new SlInput { PlayerIndex = _playerIndex, OpType = SlOp.FastDrop });
    }

    public void Reset() { }
}
