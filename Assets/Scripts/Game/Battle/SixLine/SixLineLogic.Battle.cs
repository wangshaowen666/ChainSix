using System;

public partial class SixLineLogic
{
    private const int GarbageWarningFrames = 6;

    private void ResolveGarbage()
    {
        // 双方先结算攻击，再投放；先遍历的玩家不会抢先结束对手的同帧操作。
        for (int i = 0; i < Players.Count; i++)
        {
            var p = Players[i];
            var attack = 0;
            for (int r = 0; r < p.RoundCount; r++)
            {
                var units = p.RoundPatterns[r];
                if (units == 0)
                    continue;
                attack += Rules.SingleGarbage + (units - 1) * (Rules.DoubleGarbage - Rules.SingleGarbage)
                    + r * Rules.ChainGarbage;
            }
            p.SentThisFrame = attack;
            p.TotalSent += attack;
            if (attack == 0)
                continue;
            var opponent = Players[1 - i];
            // 超出棋盘容量的待投仍保留一个溢出标记，无需储存不可能装下的无界队列。
            var pending = Math.Min(TotalCells + 1, opponent.PendingGarbage + attack);
            if (pending > opponent.PendingGarbage)
                opponent.GarbageWarningUntilFrame = LastTickFrame + GarbageWarningFrames;
            opponent.PendingGarbage = pending;
        }

        for (int i = 0; i < Players.Count; i++)
        {
            var p = Players[i];
            if (p.LockedThisFrame)
                p.GarbageReadyFrame = LastTickFrame + p.VisualEndFrame;
            if (p.PendingGarbage == 0 || p.GarbageReadyFrame < 0 || LastTickFrame < p.GarbageReadyFrame
                || LastTickFrame < p.GarbageWarningUntilFrame)
                continue;

            // 此窗口只接收一批，落完这批以后收到的攻击留给下一组三球。
            var count = p.PendingGarbage;
            p.PendingGarbage = 0;
            p.GarbageReadyFrame = -1;
            p.GarbageWarningUntilFrame = 0;
            BeginPresentation(p);
            for (int c = 0; c < TotalCells; c++)
                p.CellReady[c] = 0;
            for (int n = 0; n < count; n++)
            {
                var row = Rows - 1;
                var col = _rng.NextInt(RowCells(row));
                var color = _rng.NextInt(ColorMin, ColorMax + 1);
                if (p.Board.Get(row, col) != EmptyColor)
                {
                    p.Overflow = true;
                    break;
                }
                DropGarbage(p, col, color, n);
                p.ReceivedThisFrame++;
                p.TotalReceived++;
            }
            // 垃圾可能为对手补色，但接收当帧不反击，等其下一次落子统一扫描。
            SettlePass(p);
            p.ResolveUntilFrame = LastTickFrame + p.VisualEndFrame + 2;
        }
    }

    private void CheckGameOver()
    {
        for (int i = 0; i < Players.Count; i++)
        {
            var p = Players[i];
            p.Lost = p.Overflow;
            // 危险区给玩家留出救场空间，稳定棋盘到达最顶行才触发顶线败北。
            var ceiling = Rows - 1;
            for (int c = 0; c < RowCells(ceiling) && !p.Lost; c++)
                p.Lost = p.Board.Get(ceiling, c) != EmptyColor;
        }

        if (IsEndless)
        {
            GameOver = Players[0].Lost;
            return;
        }

        if (!Players[0].Lost && !Players[1].Lost)
            return;
        GameOver = true;
        WinnerIndex = Players[0].Lost == Players[1].Lost ? -1 : Players[0].Lost ? 1 : 0;
    }
}
