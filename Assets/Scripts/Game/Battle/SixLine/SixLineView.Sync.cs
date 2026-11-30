using System;
using UnityEngine;

public partial class SixLineView
{
    private void SyncPlayer(SixLineLogic.Player p, BoardView bv)
    {
        if (!bv.Initialized)
        {
            for (int r = 0; r < _logic.Rows; r++)
                for (int c = 0; c < _logic.RowCells(r); c++)
                {
                    var i = _logic.RowStart(r) + c;
                    if (p.Board.PieceIds[i] != 0)
                        GetCircle(bv, p.Board.PieceIds[i], p.Board.Cells[i], CellLocal(r, c, bv.Cell));
                }
            bv.Initialized = true;
            SyncBoardGuides(p.Board.Cells, bv);
        }

        if (p.PresentationFrame != bv.LastPresentationFrame && p.VisualEventCount > 0)
        {
            if (bv.Playing)
                FinishPresentation(bv);
            bv.LastPresentationFrame = p.PresentationFrame;
            bv.EventCount = p.VisualEventCount;
            bv.EventEndTime = p.VisualEndFrame * LogicStepSeconds;
            bv.EventTime = 0f;
            bv.LastChain = 0;
            bv.Playing = true;
            bv.TriActive = false;
            bv.SpecialHintsRoot.gameObject.SetActive(false);
            Array.Clear(bv.TriAnims, 0, bv.TriAnims.Length);
            Array.Copy(p.VisualEvents, bv.Events, bv.EventCount);
            Array.Clear(bv.Started, 0, bv.EventCount);
            Array.Clear(bv.Done, 0, bv.EventCount);
            Array.Copy(p.Board.PieceIds, bv.FinalIds, _logic.TotalCells);
            Array.Copy(p.Board.Cells, bv.FinalColors, _logic.TotalCells);
        }

        if (_logic.GameOver && bv.SpecialHintsRoot.gameObject.activeSelf)
            bv.SpecialHintsRoot.gameObject.SetActive(false);
        if (bv.Playing || p.Tri.State == SixLineLogic.PieceState.None)
            return;
        var tri = p.Tri;
        var center = new Vector2((tri.X.AsFloat + 1f) * bv.Cell,
            GridY(tri.Y.AsFloat + ((tri.Rotation & 1) == 0 ? 5f / 6f : 7f / 6f)) * bv.Cell);
        if (!bv.TriActive || bv.TriSeqPos != p.SeqPos)
        {
            bv.TriActive = true;
            bv.TriSeqPos = p.SeqPos;
            bv.FromCenter = bv.ToCenter = center;
            bv.TriAngle = -tri.RotationTurns * 60f;
            for (int b = 0; b < 3; b++)
                bv.TriAnims[b] = GetCircle(bv, tri.PieceIds[b], tri.Colors[b], center);
        }
        else
        {
            bv.FromCenter = bv.ToCenter;
            bv.ToCenter = center;
        }
        bv.TargetAngle = -tri.RotationTurns * 60f;
    }

    private void SyncBoardGuides(int[] cells, BoardView board)
    {
        var dangerStart = _logic.RowStart(_logic.Rows - _logic.DangerRows);
        var danger = false;
        for (int i = dangerStart; i < _logic.TotalCells && !danger; i++)
            danger = cells[i] != SixLineLogic.EmptyColor;
        board.Danger.color = DangerColor(danger);

        if (_logic.GameOver)
        {
            board.SpecialHintsRoot.gameObject.SetActive(false);
            return;
        }

        // 结算轨迹播完才展示新提示，避免提前标出画面中仍被棋子占用的格子。
        _logic.GetSpecialHints(cells, board.SpecialHintColors);
        var used = 0;
        var diameter = board.Cell * .96f;
        for (int row = 0; row < _logic.Rows; row++)
            for (int col = 0; col < _logic.RowCells(row); col++)
            {
                var mask = board.SpecialHintColors[_logic.RowStart(row) + col];
                if (mask == 0)
                    continue;

                var count = 0;
                for (int bits = mask; bits != 0; bits &= bits - 1)
                    count++;
                var size = diameter / count;
                var position = CellLocal(row, col, board.Cell);
                position.x -= (count - 1) * size * .5f;
                for (int color = SixLineLogic.ColorMin; color <= _logic.ColorMax; color++)
                {
                    if ((mask & (1 << (color - 1))) == 0)
                        continue;
                    if (used == board.SpecialHintImages.Count)
                        board.SpecialHintImages.Add(MakeImage(board.SpecialHintsRoot, $"Hint_{used}", diameter, diameter,
                            _art.Ghost != null ? _art.Ghost : SixLineHud.PlainCircle()));
                    var image = board.SpecialHintImages[used++];
                    image.rectTransform.sizeDelta = new Vector2(size, size);
                    image.rectTransform.localPosition = position;
                    var tint = PieceColor(color);
                    tint.a = .65f;
                    image.color = tint;
                    image.gameObject.SetActive(true);
                    position.x += size;
                }
            }

        for (int i = used; i < board.SpecialHintImages.Count; i++)
            board.SpecialHintImages[i].gameObject.SetActive(false);
        board.SpecialHintsRoot.gameObject.SetActive(used > 0);
    }

    private CircleAnim GetCircle(BoardView bv, int id, int color, Vector3 position)
    {
        if (bv.Live.TryGetValue(id, out var circle))
            return circle;
        if (bv.Free.Count > 0)
        {
            var last = bv.Free.Count - 1;
            circle = bv.Free[last];
            bv.Free.RemoveAt(last);
        }
        else
            circle = CreateCircle(bv, "Circle");
        circle.Id = id;
        circle.Color = color;
        circle.Pos = position;
        circle.Tr.localPosition = position;
        circle.Tr.localScale = Vector3.one;
        SetPieceArt(circle);
        circle.Tr.gameObject.SetActive(true);
        bv.Live.Add(id, circle);
        return circle;
    }

    private static void RecycleCircle(BoardView bv, CircleAnim circle)
    {
        bv.Live.Remove(circle.Id);
        circle.Tr.gameObject.SetActive(false);
        circle.Id = 0;
        bv.Free.Add(circle);
    }

    private void FinishPresentation(BoardView bv)
    {
        PlayEvents(bv, float.MaxValue);
        bv.Playing = false;
        bv.ReconcileStamp++;
        for (int r = 0; r < _logic.Rows; r++)
            for (int c = 0; c < _logic.RowCells(r); c++)
            {
                var index = _logic.RowStart(r) + c;
                var id = bv.FinalIds[index];
                if (id == 0)
                    continue;
                var a = GetCircle(bv, id, bv.FinalColors[index], CellLocal(r, c, bv.Cell));
                a.Pos = CellLocal(r, c, bv.Cell);
                a.Tr.localPosition = a.Pos;
                a.Tr.localScale = Vector3.one;
                SetPieceArt(a);
                a.Stamp = bv.ReconcileStamp;
            }
        bv.Recycle.Clear();
        foreach (var pair in bv.Live)
            if (pair.Value.Stamp != bv.ReconcileStamp)
                bv.Recycle.Add(pair.Value);
        for (int i = 0; i < bv.Recycle.Count; i++)
            RecycleCircle(bv, bv.Recycle[i]);
        SyncBoardGuides(bv.FinalColors, bv);
    }

    private static Vector3 CellLocal(int row, int col, float cell)
    {
        return new Vector3((col + .5f + (SixLineLogic.RowIsWide(row) ? 0f : .5f)) * cell,
            GridY(row + .5f) * cell);
    }
}
