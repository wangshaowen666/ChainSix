using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

public partial class SixLineView
{
    private class CircleAnim
    {
        public RectTransform Tr;
        public Image Image;
        public int Id;
        public int Color;
        public Vector3 Pos;
        public int Stamp;
    }

    private class BoardView
    {
        public RectTransform Root;
        public Vector2 SlotSize;
        public int PlayerIndex;
        public float Cell;
        public bool Initialized;
        public readonly Dictionary<int, CircleAnim> Live = new Dictionary<int, CircleAnim>();
        public List<CircleAnim> Free;
        public readonly List<CircleAnim> Recycle = new List<CircleAnim>();
        public bool TriActive;
        public int TriSeqPos = -1;
        public CircleAnim[] TriAnims;
        public Vector2 FromCenter;
        public Vector2 ToCenter;
        public float TriAngle;
        public float TargetAngle;
        public bool Playing;
        public int LastPresentationFrame = -1;
        public int EventCount;
        public float EventTime;
        public float EventEndTime;
        public SlVisualEvent[] Events;
        public bool[] Started;
        public bool[] Done;
        public int[] FinalIds;
        public int[] FinalColors;
        public int ReconcileStamp;
        public int LastChain;
        public RectTransform SpecialHintsRoot;
        public int[] SpecialHintColors;
        public readonly List<Image> SpecialHintImages = new List<Image>();
        public Image Danger;
    }

    private void UpdateAnims(BoardView bv, float alpha, float dt)
    {
        if (bv.Playing)
        {
            bv.EventTime += dt;
            PlayEvents(bv, bv.EventTime);
            if (bv.EventTime >= bv.EventEndTime)
                FinishPresentation(bv);
        }
        if (!bv.TriActive)
            return;
        var center = Vector2.Lerp(bv.FromCenter, bv.ToCenter, alpha);
        bv.TriAngle = Mathf.MoveTowards(bv.TriAngle, bv.TargetAngle, 720f * dt);
        var radius = bv.Cell * RowPitch * (2f / 3f);
        for (int b = 0; b < 3; b++)
        {
            var angle = (90f + 120f * b + bv.TriAngle) * Mathf.Deg2Rad;
            var a = bv.TriAnims[b];
            a.Pos = new Vector3(center.x + Mathf.Cos(angle) * radius, center.y + Mathf.Sin(angle) * radius);
            a.Tr.localPosition = a.Pos;
        }
    }

    private void PlayEvents(BoardView bv, float time)
    {
        for (int i = 0; i < bv.EventCount; i++)
        {
            var e = bv.Events[i];
            if (bv.Done[i] || time < e.StartFrame * LogicStepSeconds)
                continue;
            var from = new Vector3(e.FromX.AsFloat * bv.Cell, e.FromY.AsFloat * bv.Cell);
            var to = new Vector3(e.ToX.AsFloat * bv.Cell, e.ToY.AsFloat * bv.Cell);
            var a = GetCircle(bv, e.PieceId, e.Color, from);
            if (!bv.Started[i])
            {
                bv.Started[i] = true;
                if (e.Kind == SlVisualKind.Clear && e.Chain > bv.LastChain)
                {
                    bv.LastChain = e.Chain;
                    _hud?.ShowChain(bv.PlayerIndex, e.Chain, IsSpecialChain(bv, i));
                }
            }
            var u = Mathf.Clamp01((time - e.StartFrame * LogicStepSeconds) / (e.DurationFrames * LogicStepSeconds));
            if (u >= 1f)
            {
                bv.Done[i] = true;
                if (e.Kind == SlVisualKind.Clear)
                {
                    RecycleCircle(bv, a);
                    continue;
                }
                a.Pos = to;
                a.Tr.localPosition = to;
                a.Tr.localScale = Vector3.one;
                SetPieceArt(a);
                continue;
            }

            var progress = u;
            switch (e.Kind)
            {
                case SlVisualKind.Place:
                    progress = Mathf.SmoothStep(0f, 1f, u);
                    a.Pos = Vector3.Lerp(from, to, progress);
                    break;
                case SlVisualKind.Fall:
                    var frames = e.DurationFrames;
                    var t = u * frames;
                    var v = e.StartSpeed.AsFloat;
                    var g = SixLineLogic.SettleGravity.AsFloat * .5f;
                    progress = (v * t + g * t * t) / (v * frames + g * frames * frames);
                    a.Pos = Vector3.Lerp(from, to, progress);
                    break;
                case SlVisualKind.Roll:
                    var pivot = new Vector2(e.PivotX.AsFloat * bv.Cell, e.PivotY.AsFloat * bv.Cell);
                    var startVector = (Vector2)from - pivot;
                    var endVector = (Vector2)to - pivot;
                    var startAngle = Mathf.Atan2(startVector.y, startVector.x) * Mathf.Rad2Deg;
                    var endAngle = Mathf.Atan2(endVector.y, endVector.x) * Mathf.Rad2Deg;
                    var angle = (startAngle + Mathf.DeltaAngle(startAngle, endAngle) * Mathf.SmoothStep(0f, 1f, u)) * Mathf.Deg2Rad;
                    var radius = Mathf.Lerp(startVector.magnitude, endVector.magnitude, u);
                    a.Pos = new Vector3(pivot.x + Mathf.Cos(angle) * radius, pivot.y + Mathf.Sin(angle) * radius);
                    break;
                case SlVisualKind.Land:
                    a.Pos = to;
                    var squash = Mathf.Sin(u * Mathf.PI) * .05f;
                    a.Tr.localScale = new Vector3(1f + squash, 1f - squash, 1f);
                    break;
                case SlVisualKind.Clear:
                    if (e.Special)
                    {
                        UpdateSpecialClear(a, e, u);
                        break;
                    }
                    var size = u < .35f ? Mathf.Lerp(1f, 1.10f, u / .35f) : (1f - u) / .65f * 1.10f;
                    a.Tr.localScale = new Vector3(size, size, 1f);
                    if (u < .25f)
                    {
                        a.Image.sprite = SixLineHud.PlainCircle();
                        a.Image.color = Color.white;
                    }
                    else
                        SetPieceArt(a);
                    break;
            }
            a.Tr.localPosition = a.Pos;
        }
    }

    private void UpdateSpecialClear(CircleAnim circle, SlVisualEvent visual, float progress)
    {
        var flash = visual.Pattern && progress < .33f;
        circle.Image.sprite = flash || _art.Ghost == null ? SixLineHud.PlainCircle() : _art.Ghost;
        var color = PieceColor(circle.Color);
        var size = 1f;
        if (flash)
        {
            var pulse = Mathf.Sin(progress / .33f * Mathf.PI);
            color = Color.Lerp(color, Color.white, .45f + .4f * pulse);
            size += .15f * pulse;
        }
        else
        {
            var fade = visual.Pattern ? Mathf.InverseLerp(.33f, 1f, progress) : progress;
            color = Color.Lerp(color, Color.white, .32f);
            color.a = 1f - fade;
            size += .18f * fade;
        }
        circle.Image.color = color;
        circle.Tr.localScale = new Vector3(size, size, 1f);
    }

    private static bool IsSpecialChain(BoardView board, int first)
    {
        var chain = board.Events[first].Chain;
        for (int i = first; i < board.EventCount && board.Events[i].Chain == chain; i++)
            if (board.Events[i].Special)
                return true;
        return false;
    }
}
