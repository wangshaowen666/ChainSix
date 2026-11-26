/*--------------------------------------------------------------
 * File: SixLineView.Build.cs
 * Author: Wsw
 * Feedback: 614270423@qq.com
 * Time: 2026/10/22 15:40:00
 *--------------------------------------------------------------
 */

using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

public partial class SixLineView
{
    private static readonly Color[] s_palette =
    {
        new(.99f, .38f, .44f),
        new(1f, .84f, .41f),
        new(.47f, .76f, 1f),
        new(.41f, .89f, .63f),
        new(.76f, .55f, .98f),
    };

    public static Color PieceColor(int color) => color > 0 && color <= s_palette.Length ? s_palette[color - 1] : Color.white;

    private BoardView BuildBoard(RectTransform slot, string name, float cell, int playerIndex)
    {
        var bv = new BoardView
        {
            Root = BoardRect(slot, name),
            Cell = cell,
            PlayerIndex = playerIndex,
            Events = new SlVisualEvent[_logic.Players[playerIndex].VisualEvents.Length],
            Started = new bool[_logic.Players[playerIndex].VisualEvents.Length],
            Done = new bool[_logic.Players[playerIndex].VisualEvents.Length],
            FinalIds = new int[_logic.TotalCells],
            FinalColors = new int[_logic.TotalCells],
            TriAnims = new CircleAnim[3],
            Free = new List<CircleAnim>(_logic.TotalCells + 3),
        };
        bv.Root.SetAsFirstSibling();
        var w = _logic.Columns * cell;
        var h = BoardHeightCells * cell;
        var center = new Vector3(w * .5f, h * .5f);
        var boardArt = BoardRect(bv.Root, "BoardArt");
        // 棋子插值每帧更新，静态槽位留在独立画布，避免棋盘底层随之重建。
        boardArt.gameObject.AddComponent<Canvas>();
        var frame = MakeImage(boardArt, "Frame", w + cell * .32f, h + cell * .32f,
            playerIndex == 0 ? _art.BoardFrame : _art.OpponentFrame);
        frame.transform.localPosition = center;
        if (frame.sprite != null && frame.sprite.border.x > 0f)
        {
            frame.type = Image.Type.Sliced;
            frame.pixelsPerUnitMultiplier = frame.sprite.border.x / (cell * .42f);
        }
        else if (frame.sprite == null)
            frame.color = new Color(.08f, .12f, .22f);

        if (_art.Slot != null)
            for (int r = 0; r < _logic.Rows; r++)
                for (int c = 0; c < _logic.RowCells(r); c++)
                {
                    var socket = MakeImage(boardArt, $"Slot_{r}_{c}", cell * .95f, cell * .95f, _art.Slot);
                    socket.transform.localPosition = CellLocal(r, c, cell);
                }

        var dh = h - GridY(_logic.Rows - _logic.DangerRows) * cell;
        bv.Danger = MakeImage(boardArt, "Danger", w, dh, _art.Danger);
        bv.Danger.transform.localPosition = new Vector3(w * .5f, h - dh * .5f);
        bv.Danger.color = DangerColor(false);

        var landing = BoardRect(bv.Root, "LandingOutline");
        bv.LandingOutline = landing.gameObject;
        bv.LandingRings = new Image[3];
        for (int i = 0; i < bv.LandingRings.Length; i++)
            bv.LandingRings[i] = MakeImage(landing, $"Ring_{i}", cell * .96f, cell * .96f,
                _art.Ghost != null ? _art.Ghost : SixLineArt.PlainCircle());
        bv.LandingOutline.SetActive(false);

        for (int i = 0; i < _logic.TotalCells + 3; i++)
        {
            var circle = CreateCircle(bv, $"C_{i}");
            circle.Tr.gameObject.SetActive(false);
            bv.Free.Add(circle);
        }
        return bv;
    }

    private Color DangerColor(bool alert)
    {
        if (_art.Danger == null)
            return new Color(.83f, .19f, .36f, alert ? .60f : .25f);
        return new Color(1f, 1f, 1f, alert ? 1f : .58f);
    }

    private static CircleAnim CreateCircle(BoardView board, string name)
    {
        var size = board.Cell * .96f;
        var image = MakeImage(board.Root, name, size, size, null);
        return new CircleAnim { Tr = image.rectTransform, Image = image };
    }

    private void SetPieceArt(CircleAnim circle)
    {
        var sprite = _art.Piece(circle.Color);
        circle.Image.sprite = sprite != null ? sprite : SixLineArt.PlainCircle();
        circle.Image.color = sprite != null ? Color.white : PieceColor(circle.Color);
    }

    private static RectTransform BoardRect(Transform parent, string name)
    {
        var tr = (RectTransform)new GameObject(name, typeof(RectTransform)).transform;
        tr.gameObject.layer = parent.gameObject.layer;
        tr.SetParent(parent, false);
        tr.anchorMin = tr.anchorMax = Vector2.zero;
        tr.pivot = Vector2.zero;
        tr.sizeDelta = Vector2.zero;
        tr.anchoredPosition = Vector2.zero;
        return tr;
    }

    private static Image MakeImage(Transform parent, string name, float width, float height, Sprite sprite)
    {
        var tr = BoardRect(parent, name);
        tr.pivot = new Vector2(.5f, .5f);
        tr.sizeDelta = new Vector2(width, height);
        var image = tr.gameObject.AddComponent<Image>();
        image.sprite = sprite;
        image.raycastTarget = false;
        return image;
    }
}
