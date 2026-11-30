/*--------------------------------------------------------------
 * File: SixLineLogic.Match.cs
 * Author: Wsw
 * Feedback: 614270423@qq.com
 * Time: 2026/10/22 15:30:00
 *--------------------------------------------------------------
 */

/// <summary>
/// 六连珠逻辑层 · 消除与连锁（partial）：特殊图形全色消 + 同色连通块 >=6 消除，
/// 消除后沉降复扫到稳定。标记/栈/暂存数组构造期预分配，Tick 内零分配。
/// </summary>
public partial class SixLineLogic
{
    private const int SpecialLineLength = 6;
    private const int SpecialHintMinPieces = 4;

    /// <summary>消除与连锁：扫描标记 -> 消除 -> 沉降 -> 复扫，每轮连锁 +1</summary>
    private void SettleChains(Player p)
    {
        EnsurePieceIds(p);
        p.LastSettleChain = 0;
        p.LastSettleClusters = 0;
        p.RoundCount = 0;

        while (p.RoundCount < MaxSettleRounds)
        {
            var special = ScanSpecial(p, out var patterns);
            var clusters = ScanClusters(p);
            var cells = ApplyElim(p, special);
            if (cells == 0)
                break;

            SettlePass(p);

            p.LastSettleChain++;
            p.LastSettleClusters += clusters;
            p.RoundClusters[p.RoundCount] = clusters;
            p.RoundCells[p.RoundCount] = cells;
            p.RoundSpecial[p.RoundCount] = special;
            p.RoundPatterns[p.RoundCount] = patterns;
            p.RoundCount++;
        }
    }

    private readonly struct SpecialPattern
    {
        private readonly int _a, _b, _c, _d, _e, _f;
        public readonly int Previous;
        public readonly int Direction;

        public SpecialPattern(int a, int b, int c, int d, int e, int f, int previous = -1, int direction = -1)
        {
            _a = a;
            _b = b;
            _c = c;
            _d = d;
            _e = e;
            _f = f;
            Previous = previous;
            Direction = direction;
        }

        public int this[int index] => index switch
        {
            0 => _a,
            1 => _b,
            2 => _c,
            3 => _d,
            4 => _e,
            _ => _f,
        };
    }

    private SpecialPattern[] BuildSpecialPatterns()
    {
        var patterns = new System.Collections.Generic.List<SpecialPattern>();
        var line = new int[SpecialLineLength];
        for (int r = 0; r < Rows; r++)
            for (int c = 0; c < RowCells(r); c++)
            {
                var first = RowStart(r) + c;
                for (int axis = 0; axis < 3; axis++)
                {
                    var direction = axis == 0 ? 0 : axis + 3;
                    var back = axis == 0 ? 1 : 4 - axis;
                    line[0] = first;
                    int length = 1;
                    for (; length < line.Length; length++)
                    {
                        line[length] = NextPatternCell(line[length - 1], direction);
                        if (line[length] < 0)
                            break;
                    }
                    if (length == line.Length)
                        patterns.Add(new SpecialPattern(line[0], line[1], line[2], line[3], line[4], line[5],
                            Neighbor(r, c, back), direction));
                }

                if (c + 2 < RowCells(r))
                {
                    var middle = RowIsWide(r) ? c : c + 1;
                    var tip = middle + 1;
                    for (int step = -1; step <= 1; step += 2)
                    {
                        var middleRow = r + step;
                        var tipRow = r + step * 2;
                        if (tipRow < 0 || tipRow >= Rows || middle + 1 >= RowCells(middleRow) || tip >= RowCells(tipRow))
                            continue;
                        var pair = RowStart(middleRow) + middle;
                        patterns.Add(new SpecialPattern(first, first + 1, first + 2, pair, pair + 1, RowStart(tipRow) + tip));
                    }
                }

                var right = Neighbor(r, c, 0);
                var left = Neighbor(r, c, 1);
                var upperRight = Neighbor(r, c, 2);
                var upperLeft = Neighbor(r, c, 3);
                var lowerRight = Neighbor(r, c, 4);
                var lowerLeft = Neighbor(r, c, 5);
                if (right >= 0 && left >= 0 && upperRight >= 0 && upperLeft >= 0 && lowerRight >= 0 && lowerLeft >= 0)
                    patterns.Add(new SpecialPattern(right, left, upperRight, upperLeft, lowerRight, lowerLeft));
            }
        return patterns.ToArray();
    }

    private int NextPatternCell(int index, int direction) => Neighbor(_rowOf[index], _colOf[index], direction);

    private static int MatchSpecialPattern(SpecialPattern pattern, int[] cells, out int missingSlots)
    {
        missingSlots = 0;
        var emptyCount = 0;
        var color = EmptyColor;
        for (int i = 0; i < SpecialLineLength; i++)
        {
            var index = pattern[i];
            var candidate = cells[index];
            if (candidate == EmptyColor)
            {
                if (++emptyCount > SpecialLineLength - SpecialHintMinPieces)
                    return EmptyColor;
                missingSlots |= 1 << i;
            }
            else if (color == EmptyColor)
                color = candidate;
            else if (color != candidate)
                return EmptyColor;
        }
        return color;
    }

    internal void GetSpecialHints(int[] cells, int[] hints)
    {
        System.Array.Clear(hints, 0, hints.Length);
        for (int i = 0; i < _specialPatterns.Length; i++)
        {
            var pattern = _specialPatterns[i];
            var color = MatchSpecialPattern(pattern, cells, out var missingSlots);
            if (color == EmptyColor || missingSlots == 0)
                continue;
            for (int slot = 0; slot < SpecialLineLength; slot++)
                if ((missingSlots & (1 << slot)) != 0)
                    hints[pattern[slot]] |= 1 << (color - 1);
        }
    }

    private int ScanSpecial(Player p, out int patterns)
    {
        var mask = 0;
        patterns = 0;
        var cells = p.Board.Cells;
        System.Array.Clear(_patternCells, 0, _patternCells.Length);
        for (int i = 0; i < _specialPatterns.Length; i++)
        {
            var pattern = _specialPatterns[i];
            var color = MatchSpecialPattern(pattern, cells, out var missingSlots);
            if (color == EmptyColor || missingSlots != 0)
                continue;
            // 七连及以上由线首计一次，避免六格窗口重叠时重复攻击。
            if (pattern.Previous >= 0 && cells[pattern.Previous] == color)
                continue;

            mask |= 1 << (color - 1);
            patterns++;
            for (int cell = 0; cell < SpecialLineLength; cell++)
                _patternCells[pattern[cell]] = true;
            if (pattern.Direction < 0)
                continue;
            for (int cell = NextPatternCell(pattern[SpecialLineLength - 1], pattern.Direction);
                cell >= 0 && cells[cell] == color;
                cell = NextPatternCell(cell, pattern.Direction))
                _patternCells[cell] = true;
        }

        if (mask != 0)
        {
            for (int i = 0; i < TotalCells; i++)
            {
                var color = cells[i];
                if (color > 0 && (mask & (1 << (color - 1))) != 0)
                    _elim[i] = 1;
            }
        }
        return mask;
    }

    /// <summary>同色连通块 >=ClearCount 即整块标记，返回连通块数</summary>
    private int ScanClusters(Player p)
    {
        var clusters = 0;
        var cells = p.Board.Cells;

        for (int i = 0; i < TotalCells; i++)
            _visited[i] = 0;

        for (int start = 0; start < TotalCells; start++)
        {
            var color = cells[start];
            if (color == EmptyColor || _visited[start] != 0)
                continue;

            var size = 0;
            var top = 0;
            _stack[top++] = start;
            _visited[start] = 1;
            while (top > 0)
            {
                var idx = _stack[--top];
                _cluster[size++] = idx;
                var r = _rowOf[idx];
                var c = _colOf[idx];
                for (int d = 0; d < 6; d++)
                {
                    var n = Neighbor(r, c, d);
                    if (n >= 0 && _visited[n] == 0 && cells[n] == color)
                    {
                        _visited[n] = 1;
                        _stack[top++] = n;
                    }
                }
            }

            if (size < ClearCount)
                continue;

            clusters++;
            for (int i = 0; i < size; i++)
                _elim[_cluster[i]] = 1;
        }

        return clusters;
    }

    /// <summary>清空标记格并复位标记，返回消除格数</summary>
    private int ApplyElim(Player p, int special)
    {
        var cleared = 0;
        var cells = p.Board.Cells;
        var start = p.VisualEndFrame;
        for (int i = 0; i < TotalCells; i++)
        {
            if (_elim[i] == 0)
                continue;
            var row = _rowOf[i];
            var col = _colOf[i];
            var color = cells[i];
            var specialColor = (special & (1 << (color - 1))) != 0;
            var pattern = _patternCells[i];
            // 触发图形先亮起，同色棋子随后消失，统一等到本轮最后一条清除轨迹结束再沉降。
            var delay = specialColor && !pattern ? SpecialClearLeadFrames : 0;
            var duration = pattern ? ClearFrames + SpecialClearLeadFrames : ClearFrames;
            RecordVisual(p, SlVisualKind.Clear, p.Board.PieceIds[i], color, CellCenterX(row, col), CellY(row),
                CellCenterX(row, col), CellY(row), start + delay, duration,
                chain: p.RoundCount + 1, special: specialColor, pattern: pattern);
            cells[i] = EmptyColor;
            p.Board.PieceIds[i] = 0;
            _elim[i] = 0;
            cleared++;
        }
        return cleared;
    }
}
