using System;
using UnityEngine;

[Serializable]
public sealed class SixLineArt
{
    private static Sprite s_plainCircle;

    public Sprite Background;
    public Sprite BoardFrame;
    public Sprite OpponentFrame;
    public Sprite PreviewCard;
    public Sprite Slot;
    public Sprite Ghost;
    public Sprite Danger;
    public Sprite[] Pieces;
    public Sprite[] ControlIcons;
    public Sprite ExitIcon;
    public Sprite RestartIcon;
    public Sprite MoveButton;
    public Sprite MoveButtonPressed;
    public Sprite DropButton;
    public Sprite DropButtonPressed;
    public Sprite RotateButton;
    public Sprite RotateButtonPressed;

    public Sprite Piece(int color) => Pieces != null && color > 0 && color <= Pieces.Length ? Pieces[color - 1] : null;
    public Sprite ControlIcon(int column) => ControlIcons != null && column < ControlIcons.Length ? ControlIcons[column] : null;

    public static Sprite PlainCircle()
    {
        if (s_plainCircle != null)
            return s_plainCircle;
        const int size = 64;
        var texture = new Texture2D(size, size, TextureFormat.RGBA32, false)
        {
            name = "SixLinePlainCircle",
            filterMode = FilterMode.Bilinear,
            wrapMode = TextureWrapMode.Clamp,
        };
        var pixels = new Color32[size * size];
        for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
            {
                var dx = x + .5f - size * .5f;
                var dy = y + .5f - size * .5f;
                var alpha = Mathf.Clamp01(size * .5f - Mathf.Sqrt(dx * dx + dy * dy));
                pixels[y * size + x] = new Color32(255, 255, 255, (byte)(alpha * 255f));
            }
        texture.SetPixels32(pixels);
        texture.Apply(false, true);
        s_plainCircle = Sprite.Create(texture, new UnityEngine.Rect(0, 0, size, size), new Vector2(.5f, .5f),
            100f, 0, SpriteMeshType.FullRect);
        s_plainCircle.name = "SixLinePlainCircle";
        return s_plainCircle;
    }
}
