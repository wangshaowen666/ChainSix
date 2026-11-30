using System;
using System.Collections.Generic;
using System.Linq;
using Cysharp.Threading.Tasks;
using TMPro;
using UnityEngine;
using UnityEngine.AddressableAssets;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using UnityEngine.U2D;
using Object = UnityEngine.Object;

/// <summary>六连珠的竖屏布局、对局状态及触控入口。</summary>
public sealed class SixLineHud
{
    internal const string AtlasAddress = "BattlePanelAtlas";
    public const string BackgroundAddress = "SlStar_Background";

    private static readonly Color CardColor = new Color(.15f, .18f, .24f);
    private static readonly Color ButtonColor = new Color(.20f, .26f, .35f);
    private static readonly Color Gold = new Color(1f, .84f, .47f);
    private static Sprite s_plainCircle;

    private readonly RectTransform _layer;
    private readonly RectTransform _safeArea;
    private readonly Image _background;
    private RectTransform _root;
    private readonly TMP_FontAsset _font;
    private readonly SpriteResources _art;
    private readonly SlTouchInput _input;
    private readonly TMP_Text _status;
    private readonly TMP_Text _endlessStats;
    private readonly TMP_Text _result;
    private readonly TMP_Text _ready;
    private readonly TMP_Text _warning;
    private readonly RectTransform _controls;
    private readonly Image[] _preview = new Image[3];
    private readonly TMP_Text[] _chainTexts = new TMP_Text[2];
    private readonly float[] _chainTimes = new float[2];
    private Vector2 _lastSafeSize;
    private int _lastReadyLabel = -1;
    private int _lastSecond = -1;
    private int _lastSettleFrame = -1;
    private int _bestChain;
    private int _warningCount;
    private long _cleared;
    private bool _ended;

    public RectTransform MainBoardSlot { get; }
    public RectTransform OpponentBoardSlot { get; }

    internal SixLineHud(Transform parent, TMP_FontAsset font, SpriteResources art, bool endless, SlTouchInput input, Action restart, Action exit)
    {
        _art = art;
        _font = font != null ? font : TMP_Settings.defaultFontAsset;
        _input = input;
        _layer = Rect(parent, "SixLineLayer", Vector2.zero, Vector2.one);
        var background = Rect(_layer, "StarBackground", Vector2.zero, Vector2.one);
        Background(background, new Color(.08f, .11f, .19f));
        _background = background.GetComponent<Image>();
        _safeArea = Rect(_layer, "SixLineSafeArea", Vector2.zero, Vector2.one);
        _safeArea.gameObject.AddComponent<SafeArea>().AvoidWeChatCapsule();
        var center = new Vector2(.5f, .5f);
        _root = Rect(_safeArea, "SixLineHud", center, center);

        var mode = endless ? "无尽模式" : "双人预览";
        var header = Rect(_root, "Header", new Vector2(.034f, .95f), new Vector2(.966f, .998f));
        ActionButton(header, "退出", new Vector2(0f, 0f), new Vector2(.18f, 1f), _art.ExitIcon, _art.MoveButton, _art.MoveButtonPressed, exit);
        Text(header, "Mode", mode, 25, new Vector2(.20f, .38f), new Vector2(.80f, 1f));
        _status = Text(header, "Time", "", 18, new Vector2(.20f, 0f), new Vector2(.80f, .40f));
        _status.color = Gold;
        ActionButton(header, "重开", new Vector2(.82f, 0f), Vector2.one, _art.RestartIcon, _art.RotateButton, _art.RotateButtonPressed, restart);

        var previewCard = endless
            ? Rect(_root, "Next", new Vector2(.034f, .757f), new Vector2(.966f, .927f))
            : Rect(_root, "Next", new Vector2(.034f, .742f), new Vector2(.31f, .862f));
        Background(previewCard, CardColor, _art.PreviewCard);
        var next = endless ? Rect(previewCard, "NextPiece", Vector2.zero, new Vector2(.44f, 1f)) : previewCard;
        Text(next, "Title", "下一组", endless ? 22 : 20, new Vector2(0f, .65f), Vector2.one).color = Gold;
        BuildPreview(next, endless ? 32f : 22f);

        MainBoardSlot = endless
            ? Rect(_root, "MainBoardSlot", new Vector2(.034f, .123f), new Vector2(.966f, .738f))
            : Rect(_root, "MainBoardSlot", new Vector2(.034f, .115f), new Vector2(.966f, .681f));
        if (endless)
        {
            _endlessStats = Text(previewCard, "Stats", "消除 0 颗\n最高 0 连锁", 22,
                new Vector2(.44f, .12f), new Vector2(.99f, .88f));
        }
        else
        {
            Text(_root, "OpponentTitle", "对手", 20, new Vector2(.54f, .923f), new Vector2(.966f, .949f)).color = Gold;
            OpponentBoardSlot = Rect(_root, "OpponentBoardSlot", new Vector2(.54f, .690f), new Vector2(.966f, .920f));
            _chainTexts[1] = Text(OpponentBoardSlot, "OpponentChain", "", 18, new Vector2(0f, .15f), new Vector2(1f, .45f));

            var warning = Rect(MainBoardSlot, "GarbageWarning", new Vector2(.25f, .79f), new Vector2(.75f, .87f));
            Background(warning, new Color(.49f, .14f, .10f, .96f));
            _warning = Text(warning, "Count", "", 24, Vector2.zero, Vector2.one);
            _warning.color = Gold;
            warning.gameObject.SetActive(false);
        }
        _chainTexts[0] = Text(MainBoardSlot, "Chain", "", 33, new Vector2(0f, .57f), new Vector2(1f, .72f));
        _ready = Text(MainBoardSlot, "Ready", "", 76, new Vector2(.18f, .36f), new Vector2(.82f, .60f));
        _ready.color = Gold;
        _ready.gameObject.SetActive(false);
        var result = Rect(MainBoardSlot, "Result", new Vector2(.15f, .35f), new Vector2(.85f, .60f));
        Background(result, new Color(.12f, .16f, .23f, .98f));
        _result = Text(result, "Label", "", 38, Vector2.zero, Vector2.one);
        result.gameObject.SetActive(false);

        _controls = Rect(_root, "Controls", new Vector2(.034f, .018f), new Vector2(.966f, .101f));
        InputButton("左", 0, SlOp.MoveLeft);
        InputButton("右", 1, SlOp.MoveRight);
        InputButton("加速", 2, SlOp.FastDrop);
        InputButton("逆转", 3, SlOp.RotateCCW);
        InputButton("顺转", 4, SlOp.RotateCW);
    }

    public bool UpdateLayout()
    {
        if (_root == null)
            return false;
        var size = _safeArea.rect.size;
        if (size.x <= 0f || size.y <= 0f)
            return false;
        if (size != _lastSafeSize)
        {
            _lastSafeSize = size;
            // 窄屏吃满安全区宽度，宽窗口里也保持竖屏，避免棋盘和按键分离。
            const float width = 540f;
            var scale = Mathf.Min(size.x / width, size.y / 960f);
            _root.localScale = new Vector3(scale, scale, 1f);
            _root.sizeDelta = new Vector2(width, Mathf.Min(size.y / scale, 1200f));
        }
        return true;
    }

    public void Refresh(SixLineLogic logic, bool showResult = true)
    {
        if (_root == null)
            return;
        var second = (int)((long)logic.LastTickFrame * SixLineLogic.LogicFrameMs / 1000);
        if (second != _lastSecond)
        {
            _lastSecond = second;
            _status.text = $"{second / 60:00}:{second % 60:00}";
        }
        var player = logic.Players[0];
        for (int i = 0; i < _preview.Length; i++)
        {
            var color = player.PreviewColors[i];
            var sprite = _art.Piece(color);
            _preview[i].sprite = sprite != null ? sprite : PlainCircle();
            _preview[i].color = sprite != null ? Color.white : SixLineView.PieceColor(color);
        }

        if (logic.IsEndless)
        {
            if (player.LockedThisFrame && _lastSettleFrame != logic.LastTickFrame)
            {
                _lastSettleFrame = logic.LastTickFrame;
                _bestChain = Mathf.Max(_bestChain, player.LastSettleChain);
                for (int r = 0; r < player.RoundCount; r++)
                    _cleared += player.RoundCells[r];
                _endlessStats.text = $"消除 {_cleared} 颗\n最高 {_bestChain} 连锁";
            }
        }
        else
        {
            var pending = logic.GameOver ? 0 : player.PendingGarbage;
            if (pending != _warningCount)
            {
                _warningCount = pending;
                _warning.rectTransform.parent.gameObject.SetActive(pending > 0);
                if (pending > 0)
                    _warning.text = $"垃圾预警 ×{pending}";
            }
        }
        if (logic.GameOver && !_ended)
            _controls.gameObject.SetActive(false);
        if (logic.GameOver && showResult && !_ended)
        {
            _ended = true;
            _result.text = logic.IsEndless ? $"本局结束\n消除 {_cleared} 颗" : logic.WinnerIndex switch
            {
                0 => "你赢了",
                1 => "对手获胜",
                _ => "平局",
            };
            _result.rectTransform.parent.gameObject.SetActive(true);
        }
    }

    public void ShowChain(int player, int chain, bool special)
    {
        if (_root == null || _chainTexts[player] == null)
            return;
        _chainTexts[player].text = player == 1 ? $"{chain} 连锁" : special ? $"同色全消 · {chain} 连锁" :
            chain > 1 ? $"{chain} 连锁" : "六连消除";
        _chainTimes[player] = .7f;
    }

    public void UpdateReady(int remainingFrames, int currentFrame, bool gameOver)
    {
        if (_root == null)
            return;
        var seconds = (remainingFrames * SixLineLogic.LogicFrameMs + 999) / 1000;
        var label = gameOver ? -1 : seconds > 0 ? seconds : currentFrame < 8 ? 0 : -1;
        if (_lastReadyLabel == label)
            return;
        _lastReadyLabel = label;
        _ready.gameObject.SetActive(label >= 0);
        if (label >= 0)
            _ready.text = label == 0 ? "开始" : label.ToString();
    }

    public void UpdateEffects(float dt)
    {
        if (_root == null)
            return;
        for (int i = 0; i < _chainTexts.Length; i++)
        {
            if (_chainTimes[i] <= 0f)
                continue;
            _chainTimes[i] = Mathf.Max(0f, _chainTimes[i] - dt);
            _chainTexts[i].color = new Color(Gold.r, Gold.g, Gold.b, Mathf.Clamp01(_chainTimes[i] / .25f));
        }
    }

    public void SetBackground(Sprite sprite)
    {
        if (_root == null || sprite == null)
            return;
        _background.sprite = sprite;
        _background.color = Color.white;
        var fitter = _background.GetComponent<AspectRatioFitter>() ?? _background.gameObject.AddComponent<AspectRatioFitter>();
        fitter.aspectRatio = sprite.rect.width / sprite.rect.height;
        fitter.aspectMode = AspectRatioFitter.AspectMode.EnvelopeParent;
    }

    public void Dispose()
    {
        if (_root == null)
            return;
        _input.Reset();
        _layer.gameObject.SetActive(false);
        Object.Destroy(_layer.gameObject);
        _root = null;
    }

    private void BuildPreview(Transform parent, float diameter)
    {
        var rowPitch = diameter * SixLineLogic.RowPitch.AsFloat;
        var center = new Vector2(.5f, .37f);
        for (int i = 0; i < _preview.Length; i++)
        {
            var rt = Rect(parent, "Ball" + i, center, center);
            rt.sizeDelta = new Vector2(diameter, diameter);
            rt.anchoredPosition = new Vector2(i == 0 ? 0f : i == 1 ? -diameter * .5f : diameter * .5f,
                i == 0 ? rowPitch * .5f : -rowPitch * .5f);
            var image = rt.gameObject.AddComponent<Image>();
            image.raycastTarget = false;
            _preview[i] = image;
        }
    }

    private static RectTransform Rect(Transform parent, string name, Vector2 min, Vector2 max)
    {
        var go = new GameObject(name, typeof(RectTransform));
        go.layer = parent.gameObject.layer;
        var rt = (RectTransform)go.transform;
        rt.SetParent(parent, false);
        rt.anchorMin = min;
        rt.anchorMax = max;
        rt.offsetMin = rt.offsetMax = Vector2.zero;
        return rt;
    }

    private TMP_Text Text(Transform parent, string name, string value, float size, Vector2 min, Vector2 max)
    {
        var rt = Rect(parent, name, min, max);
        var text = rt.gameObject.AddComponent<TextMeshProUGUI>();
        text.font = _font;
        text.fontSize = size;
        text.color = Color.white;
        text.alignment = TextAlignmentOptions.Center;
        text.raycastTarget = false;
        text.text = value;
        return text;
    }

    private static void Background(RectTransform rt, Color color, Sprite sprite = null)
    {
        var image = rt.gameObject.AddComponent<Image>();
        image.color = sprite != null ? Color.white : color;
        image.sprite = sprite;
        if (sprite != null && sprite.border != Vector4.zero)
        {
            image.type = Image.Type.Sliced;
            image.pixelsPerUnitMultiplier = 2f;
        }
        image.raycastTarget = false;
    }

    private void ActionButton(Transform parent, string label, Vector2 min, Vector2 max,
        Sprite icon, Sprite normal, Sprite pressed, Action action)
    {
        var rt = Rect(parent, label, min, max);
        var image = ButtonImage(rt, normal, ButtonColor);
        ButtonContent(rt, label, icon, 23);
        var button = rt.gameObject.AddComponent<Button>();
        button.targetGraphic = image;
        if (pressed != null)
        {
            button.transition = Selectable.Transition.SpriteSwap;
            button.spriteState = new SpriteState { pressedSprite = pressed };
        }
        button.onClick.AddListener(() => action());
    }

    private void InputButton(string label, int column, int op)
    {
        var rt = Rect(_controls, label, new Vector2(column * .2f + .006f, 0f),
            new Vector2((column + 1) * .2f - .006f, 1f));
        var drop = op == SlOp.FastDrop;
        var rotate = op == SlOp.RotateCCW || op == SlOp.RotateCW;
        var normal = drop ? _art.DropButton : rotate ? _art.RotateButton : _art.MoveButton;
        var pressed = drop ? _art.DropButtonPressed : rotate ? _art.RotateButtonPressed : _art.MoveButtonPressed;
        var image = ButtonImage(rt, normal, drop ? new Color(.17f, .38f, .48f) : ButtonColor);
        var normalColor = image.color;
        ButtonContent(rt, label, _art.ControlIcon(column), 27);
        var trigger = rt.gameObject.AddComponent<EventTrigger>();
        var pointers = new HashSet<int>();
        AddTrigger(trigger, EventTriggerType.PointerDown, data =>
        {
            if (pointers.Add(((PointerEventData)data).pointerId))
            {
                _input.Press(op);
                if (pressed != null)
                    image.sprite = pressed;
                else
                    image.color = Color.Lerp(normalColor, Color.white, .25f);
            }
        });
        Action<BaseEventData> release = data =>
        {
            if (pointers.Remove(((PointerEventData)data).pointerId) && pointers.Count == 0)
            {
                _input.Release(op);
                image.sprite = normal;
                image.color = normalColor;
            }
        };
        AddTrigger(trigger, EventTriggerType.PointerUp, release);
        AddTrigger(trigger, EventTriggerType.PointerExit, release);
    }

    private static Image ButtonImage(RectTransform rt, Sprite sprite, Color fallback)
    {
        var image = rt.gameObject.AddComponent<Image>();
        image.sprite = sprite;
        image.color = sprite != null ? Color.white : fallback;
        image.preserveAspect = sprite != null;
        return image;
    }

    private void ButtonContent(RectTransform rt, string label, Sprite icon, float size)
    {
        if (icon == null)
        {
            Text(rt, "Label", label, size, Vector2.zero, Vector2.one);
            return;
        }
        var content = Rect(rt, "Icon", new Vector2(.08f, .08f), new Vector2(.92f, .92f));
        var image = content.gameObject.AddComponent<Image>();
        image.sprite = icon;
        image.preserveAspect = true;
        image.raycastTarget = false;
    }

    private static void AddTrigger(EventTrigger trigger, EventTriggerType type, Action<BaseEventData> action)
    {
        var entry = new EventTrigger.Entry { eventID = type };
        entry.callback.AddListener(data => action(data));
        trigger.triggers.Add(entry);
    }

    internal static Sprite PlainCircle()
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

    internal sealed class SpriteResources : IDisposable
    {
        private readonly List<Sprite> _atlasSprites = new List<Sprite>();
        private bool _ownsAtlas;
        private bool _ownsBackground;
        private bool _disposed;

        public Sprite Background { get; private set; }
        public Sprite BoardFrame { get; private set; }
        public Sprite OpponentFrame { get; private set; }
        public Sprite PreviewCard { get; private set; }
        public Sprite Slot { get; private set; }
        public Sprite Ghost { get; private set; }
        public Sprite Danger { get; private set; }
        private Sprite[] Pieces { get; set; }
        private Sprite[] ControlIcons { get; set; }
        public Sprite ExitIcon { get; private set; }
        public Sprite RestartIcon { get; private set; }
        public Sprite MoveButton { get; private set; }
        public Sprite MoveButtonPressed { get; private set; }
        public Sprite DropButton { get; private set; }
        public Sprite DropButtonPressed { get; private set; }
        public Sprite RotateButton { get; private set; }
        public Sprite RotateButtonPressed { get; private set; }

        public static async UniTask<SpriteResources> LoadAsync()
        {
            var atlas = await CoreMgr.Res.LoadAsync<SpriteAtlas>(AtlasAddress);
            var art = new SpriteResources { _ownsAtlas = atlas != null };
            try
            {
                if (atlas != null)
                    art.AssignAtlasSprites(atlas);
                return art;
            }
            catch
            {
                art.Dispose();
                throw;
            }
        }

        public async UniTask<Sprite> LoadBackgroundAsync()
        {
            if (_disposed || !Addressables.ResourceLocators.Any(locator => locator.Locate(BackgroundAddress, null, out _)))
                return null;
            var sprite = await CoreMgr.Res.LoadAsync<Sprite>(BackgroundAddress);
            if (sprite == null)
                return null;
            if (_disposed)
            {
                CoreMgr.Res.Unload(BackgroundAddress);
                return null;
            }
            _ownsBackground = true;
            return Background = sprite;
        }

        private void AssignAtlasSprites(SpriteAtlas atlas)
        {
            Sprite Get(string name)
            {
                var sprite = atlas.GetSprite("SlStar_" + name);
                if (sprite == null)
                    Log.Warning("战斗图集缺少 Sprite:", name);
                else
                    _atlasSprites.Add(sprite);
                return sprite;
            }

            BoardFrame = Get("BoardFrame");
            OpponentFrame = Get("OpponentFrame");
            PreviewCard = Get("PreviewCard");
            Slot = Get("Slot");
            Ghost = Get("Ghost");
            Danger = Get("Danger");
            Pieces = new[] { Get("PieceRed"), Get("PieceYellow"), Get("PieceBlue"), Get("PieceGreen"), Get("PiecePurple") };
            ControlIcons = new[] { Get("IconLeft"), Get("IconRight"), Get("IconDrop"), Get("IconRotateCCW"), Get("IconRotateCW") };
            ExitIcon = Get("IconExit");
            RestartIcon = Get("IconRestart");
            MoveButton = Get("Button");
            MoveButtonPressed = Get("ButtonPressed");
            DropButton = Get("ButtonAccent");
            DropButtonPressed = Get("ButtonAccentPressed");
            RotateButton = Get("ButtonRotate");
            RotateButtonPressed = Get("ButtonRotatePressed");
        }

        public void Dispose()
        {
            _disposed = true;
            foreach (var sprite in _atlasSprites)
                Object.Destroy(sprite);
            _atlasSprites.Clear();
            if (_ownsAtlas)
            {
                CoreMgr.Res.Unload(AtlasAddress);
                _ownsAtlas = false;
            }
            if (_ownsBackground)
            {
                CoreMgr.Res.Unload(BackgroundAddress);
                _ownsBackground = false;
            }
        }

        public Sprite Piece(int color) => Pieces != null && color > 0 && color <= Pieces.Length ? Pieces[color - 1] : null;
        public Sprite ControlIcon(int column) => ControlIcons != null && column >= 0 && column < ControlIcons.Length ? ControlIcons[column] : null;
    }
}
