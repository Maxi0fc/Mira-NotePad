using System.Reflection;
using System.Collections.Generic;
using NotePadMod.Assets;
using NotePadMod.Compatibility;
using NotePadMod.Patches;
using Reactor.Utilities.Attributes;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.Rendering;
using UnityEngine.UI;
using TMPro;

namespace NotePadMod.UI;

[RegisterInIl2Cpp]
public class NotePadWindow(nint ptr) : Minigame(ptr)
{
    private sealed class RoleInfoEntry
    {
        public GameObject Holder = null!;
        public ChatBubble Bubble = null!;
        public NetworkedPlayerInfo? Player;
        public bool CustomAvatar;
        public List<AvatarPart> Avatar = new();
        public Dictionary<int, Material> CleanMaterials = new();
        public HashSet<int> CleanIds = new();
        public string Title = "";
        public string Message = "";
        public bool Prepared;
        public GameObject? DeleteButton;
    }

    private sealed class AvatarPart
    {
        public SpriteRenderer Target = null!;
        public Sprite? Sprite;
        public Material? Material;
        public MaterialPropertyBlock Block = null!;
        public Color Color;
        public bool Enabled;
        public bool FlipX;
        public bool FlipY;
    }

    private enum NoteTab
    {
        General,
        RoleInfo,
    }

    private static readonly BepInEx.Logging.ManualLogSource Log =
        BepInEx.Logging.Logger.CreateLogSource("NotePad");

    private static NotePadWindow? _instance;
    private static float _lastToggle = -1f;
    private string _content  = "";
    private int    _cursorPos = 0;
    private readonly List<RoleInfoEntry> _roleInfoEntries = new();
    private int    _firstRoleBubble;
    private Rect   _roleView;
    private float  _dragY;
    private NoteTab _activeTab = NoteTab.General;
    private bool   _focused  = false;
    private float  _cursorBlink  = 0f;
    private bool   _cursorVisible = true;
    private TouchScreenKeyboard? _touchKeyboard;
    private TextMeshPro? _displayTmp;
    private TextMeshPro? _titleTmp;
    private int _firstVisibleLine;
    private float _scrollRemainder;
    private float _backspaceHeld = 0f;
    private float _deleteHeld    = 0f;
    private GameObject?    _panelInstance;
    private GameObject?    _tabButton;
    private GameObject?    _linesObject;
    private GameObject?    _roleInfoLineOverlay;
    private SpriteRenderer? _backgroundRenderer;
    private Transform?     _scaleRoot;
    private Color _generalBackgroundColor = Color.white;
    private Sprite? _generalBackgroundSprite;
    private Sprite? _roleInfoBackgroundSprite;
    private static readonly Color32 RoleInfoBodyColor = new(163, 220, 232, 255);
    private Sprite? _generalTabSprite;
    private Sprite? _roleInfoTabSprite;
    private const float SlideDuration = 0.25f;
    private const float SlideDistance = 6f;
    private float _slideTime;
    private bool  _slideStarting;
    private bool  _closing;
    private const float HoldDelay  = 0.4f;
    private const float HoldRepeat = 0.05f;
    private const int   MaxLines   = 13;
    private const float WindowZ       = -50f;
    private const float BubbleGap     = 0.12f;
    private const float DragStep      = 0.4f;
    private const float TextPadding   = 0.25f;
    private const float TextWidthFrac = 0.85f;
    private const float TextTopOffset = 0.26f;
    private const float LinePitch     = 1.87f;
    private const float OutlineWidth  = 0.2f;
    private const float SideButtonScale = 0.55f;
    private const float SideButtonLabelFontSize = 1.55f;
    private const float SideButtonLabelYOffset = -0.27f;
    private static readonly Color GeneralTabLabelColor = new Color32(83, 129, 99, 255);
    private static readonly Color RoleInfoTabLabelColor = new Color32(80, 125, 130, 255);
    private static readonly Color OutlineColor = Color.black;

    private static Color GetTextColor()
    {
        var settings = NotePadPlugin.Settings;
        return settings.TextColor.Value switch
        {
            NotepadTextColor.Red    => Color.red,
            NotepadTextColor.Yellow => Color.yellow,
            NotepadTextColor.Green  => Color.green,
            NotepadTextColor.Cyan   => Color.cyan,
            NotepadTextColor.Grey   => Color.grey,
            _ => Color.white,
        };
    }

    private static string? GetPlainTextColorTag()
    {
        var settings = NotePadPlugin.Settings;
        return settings.TextColor.Value == NotepadTextColor.Black ? "#000000" : null;
    }
    public static bool IsOpen => _instance != null && _instance.gameObject.activeSelf && !_instance._closing;
    private static Vector3 GetWindowPosition() => new Vector3(0f, 0f, WindowZ);

    private static void StopLocalPlayer()
    {
        var player = PlayerControl.LocalPlayer;
        if (player?.MyPhysics?.body != null)
            player.MyPhysics.body.velocity = Vector2.zero;
    }

    private void OpenTouchKeyboard()
    {
        if (!Application.isMobilePlatform || !TouchScreenKeyboard.isSupported) return;

        _touchKeyboard = TouchScreenKeyboard.Open(
            _content,
            TouchScreenKeyboardType.Default,
            false,
            true,
            false,
            false,
            "Notepad");
    }

    private void CloseTouchKeyboard()
    {
        if (_touchKeyboard == null) return;
        _touchKeyboard.active = false;
        _touchKeyboard = null;
    }

    public static void Toggle()
    {
        if (IsOpen) { CloseWindow(); return; }
        if (Time.time - _lastToggle < 0.3f) return;
        _lastToggle = Time.time;
        Open();
    }

    private static void EnsureInstance()
    {
        if (_instance != null) return;
        if (HudManager.Instance == null) return;

        var go = new GameObject("NotePadWindow");
        go.SetActive(false);
        go.transform.SetParent(HudManager.Instance.transform, false);
        _instance = go.AddComponent<NotePadWindow>();
    }

    public static void Open()
    {
        EnsureInstance();
        if (_instance == null) return;

        _instance._closing = false;
        _instance._slideTime = 0f;
        _instance._slideStarting = true;
        _instance.transform.localPosition = GetWindowPosition() + Vector3.down * SlideDistance;
        ApplyScale();
        _instance.gameObject.SetActive(true);
        _instance.transform.SetAsLastSibling();
        _instance._focused = true;
        if (_instance._activeTab == NoteTab.General)
            _instance.OpenTouchKeyboard();
        _instance.LayoutRoleBubbles();

        StopLocalPlayer();
        Input.ResetInputAxes();
    }

    public static void ApplyScale()
    {
        if (_instance == null || _instance._scaleRoot == null) return;

        float scale = Mathf.Clamp(NotePadPlugin.Settings.ScaleFactor.Value, 0.1f, 1f);
        _instance._scaleRoot.localScale = Vector3.one * scale;
    }

    public static void AppendText(string text)
    {
        EnsureInstance();
        if (_instance == null) return;

        _instance.AppendGeneralText(text);
    }

    public static void AppendRoleInfoText(string text) => AppendText(text);

    public static void AddRoleBubble(ChatBubble source, string title, string message)
    {
        EnsureInstance();
        if (_instance == null) return;

        _instance.AddRoleInfoEntry(source, title, message);
    }

    public static void CloseWindow()
    {
        if (!IsOpen) return;

        _instance!._focused = false;
        _instance.CloseTouchKeyboard();
        _instance._closing = true;
        _instance._slideTime = 0f;

        StopLocalPlayer();
        Input.ResetInputAxes();
    }

    public static void CloseImmediately()
    {
        if (_instance != null)
        {
            _instance._focused = false;
            _instance.CloseTouchKeyboard();
            _instance.FinishClose();
        }

        StopLocalPlayer();
        Input.ResetInputAxes();
    }

    private void FinishClose()
    {
        _closing = false;
        gameObject.SetActive(false);
    }

    private void SlideOutOfView()
    {
        _slideTime += Mathf.Min(Time.unscaledDeltaTime, 1f / 30f);
        float progress = Mathf.Clamp01(_slideTime / SlideDuration);
        float travelled = Mathf.Pow(progress, 3f);
        transform.localPosition = GetWindowPosition() + Vector3.down * (SlideDistance * travelled);
        if (progress >= 1f)
            FinishClose();
    }

    public static void ClearText()
    {
        RoleInfoPatch.ResetCapture();
        if (_instance == null) return;
        _instance._content = "";
        _instance._cursorPos = 0;
        _instance._firstVisibleLine = 0;
        _instance.ClearRoleInfoEntries();
        _instance.UpdateDisplay();
    }

    private void AppendGeneralText(string text)
    {
        string separator = _content.Length > 0 ? "\n" : "";
        _content += separator + text;
        _cursorPos = _content.Length;
        UpdateDisplay();
    }

    private void AddRoleInfoEntry(ChatBubble source, string title, string message)
    {
        var holder = new GameObject("RoleBubble");
        holder.layer = 5;
        holder.SetActive(false);
        holder.transform.SetParent(transform, false);
        holder.AddComponent<SortingGroup>().sortingOrder = PanelSortingOrder + 4000;

        var bubble = Object.Instantiate(source, holder.transform);
        bubble.transform.localPosition = Vector3.zero;
        bubble.transform.localScale = Vector3.one;
        bubble.gameObject.SetActive(true);
        SetLayerRecursively(bubble.gameObject, 5);

        _roleInfoEntries.Insert(0, new RoleInfoEntry
        {
            Holder = holder,
            Bubble = bubble,
            Avatar = CopyAvatar(source, bubble),
            Player = source.playerInfo,
            CustomAvatar = !source.Player.cosmetics.currentBodySprite.BodySprite.enabled,
            Title = title,
            Message = message,
        });
        _firstRoleBubble = 0;
        LayoutRoleBubbles();
    }

    private void PrepareRoleBubble(RoleInfoEntry entry)
    {
        if (entry.Prepared) return;
        entry.Prepared = true;
        if (entry.Player != null && !entry.CustomAvatar)
        {
            entry.Bubble.Player.UpdateFromEitherPlayerDataOrCache(entry.Player, PlayerOutfitType.Default, PlayerMaterial.MaskType.None, false, null);
            entry.Bubble.Player.ToggleName(false);
        }
        var name = entry.Bubble.NameText;
        name.gameObject.SetActive(true);
        name.enabled = true;
        name.text = entry.Title;
        TouIntegration.RestoreWikiLinks(entry.Bubble.TextArea, entry.Message);
        UnmaskBubble(entry.Bubble);
        RaisePlayer(entry.Bubble);
        name.ForceMeshUpdate();
        entry.Bubble.TextArea.ForceMeshUpdate();
        FixBubbleLayers(entry);
        LogBubble(entry.Bubble);
    }

    private static void RaisePlayer(ChatBubble bubble)
    {
        var player = bubble.Player.gameObject;
        var group = player.GetComponent<SortingGroup>();
        if (group == null)
            group = player.AddComponent<SortingGroup>();
        group.sortingLayerID = bubble.Background.sortingLayerID;
        group.sortingOrder = bubble.Background.sortingOrder + 1;
    }

    private static readonly Dictionary<int, Material> _unmaskedMaterials = new();
    private static readonly HashSet<int> _unmaskedIds = new();

    private static void FixBubbleLayers(RoleInfoEntry entry)
    {
        var bubble = entry.Bubble;
        var body = bubble.TextArea.GetComponent<MeshRenderer>();
        var title = bubble.NameText.GetComponent<MeshRenderer>();
        int textOrder = bubble.Background.sortingOrder + 2;
        foreach (var renderer in new[] { body, title })
        {
            if (renderer == null) continue;
            renderer.enabled = true;
            renderer.sortingLayerID = bubble.Background.sortingLayerID;
            renderer.sortingOrder = textOrder;
        }

        UnmaskText(bubble.NameText);
        UnmaskText(bubble.TextArea);

        FixSubMeshes(bubble.NameText);
        FixSubMeshes(bubble.TextArea);

        foreach (var part in entry.Avatar)
            ApplyAvatarPart(part);
        OrderAvatar(bubble);
        UnmaskAvatar(entry);
    }

    private static void UnmaskAvatar(RoleInfoEntry entry)
    {
        foreach (var renderer in entry.Bubble.Player.GetComponentsInChildren<SpriteRenderer>(true))
        {
            var source = renderer.sharedMaterial;
            if (source == null || entry.CleanIds.Contains(source.GetInstanceID())) continue;

            bool usesPlayerColors = source.HasProperty("_BodyColor");
            if (!entry.CleanMaterials.TryGetValue(source.GetInstanceID(), out var clean) || clean == null)
            {
                clean = usesPlayerColors
                    ? new Material(HatManager.Instance.PlayerMaterial)
                    : new Material(Shader.Find("Sprites/Default"));
                clean.hideFlags |= HideFlags.HideAndDontSave;
                if (clean.HasProperty("_MaskLayer")) clean.SetFloat("_MaskLayer", 0f);
                if (clean.HasProperty("_StencilComp")) clean.SetFloat("_StencilComp", 8f);
                entry.CleanMaterials[source.GetInstanceID()] = clean;
                entry.CleanIds.Add(clean.GetInstanceID());
            }

            if (usesPlayerColors)
            {
                clean.SetColor("_BodyColor", source.GetColor("_BodyColor"));
                clean.SetColor("_BackColor", source.GetColor("_BackColor"));
                clean.SetColor("_VisorColor", source.GetColor("_VisorColor"));
            }
            renderer.sharedMaterial = clean;
        }
    }

    private static void OrderAvatar(ChatBubble bubble)
    {
        var renderers = new List<SpriteRenderer>();
        foreach (var renderer in bubble.Player.GetComponentsInChildren<SpriteRenderer>(true))
            renderers.Add(renderer);
        renderers.Sort((a, b) => b.transform.position.z.CompareTo(a.transform.position.z));
        for (int i = 0; i < renderers.Count; i++)
        {
            renderers[i].maskInteraction = SpriteMaskInteraction.None;
            renderers[i].sortingLayerID = bubble.Background.sortingLayerID;
            renderers[i].sortingOrder = 200 + i;
        }
    }

    private static List<AvatarPart> CopyAvatar(ChatBubble source, ChatBubble copy)
    {
        var parts = new List<AvatarPart>();
        var from = source.Player.GetComponentsInChildren<SpriteRenderer>(true);
        var to = copy.Player.GetComponentsInChildren<SpriteRenderer>(true);
        if (from.Length != to.Length)
            Log.LogWarning($"Avatar copy mismatch: {from.Length} source renderers, {to.Length} copied.");

        for (int i = 0; i < from.Length && i < to.Length; i++)
        {
            var renderer = from[i];
            Material? material = null;
            if (renderer.sharedMaterial != null)
            {
                material = new Material(renderer.sharedMaterial);
                material.hideFlags |= HideFlags.HideAndDontSave;
                material.SetFloat("_StencilComp", 8f);

                var player = source.playerInfo;
                if (player != null)
                {
                    int colorId = player.DefaultOutfit.ColorId;
                    if (colorId >= 0 && colorId < Palette.PlayerColors.Length)
                    {
                        material.SetColor("_BodyColor", Palette.PlayerColors[colorId]);
                        material.SetColor("_BackColor", Palette.ShadowColors[colorId]);
                        material.SetColor("_VisorColor", Palette.VisorColor);
                    }
                }
            }

            var block = new MaterialPropertyBlock();
            renderer.GetPropertyBlock(block);

            parts.Add(new AvatarPart
            {
                Target = to[i],
                Sprite = renderer.sprite,
                Material = material,
                Block = block,
                Color = renderer.color,
                Enabled = renderer.enabled,
                FlipX = renderer.flipX,
                FlipY = renderer.flipY,
            });
        }

        return parts;
    }

    private static void ApplyAvatarPart(AvatarPart part)
    {
        var target = part.Target;
        if (target == null || part.Sprite == null) return;
        target.sprite = part.Sprite;
        if (part.Material != null)
            target.sharedMaterial = part.Material;
        target.SetPropertyBlock(part.Block);
        target.color = part.Color;
        target.enabled = part.Enabled;
        target.flipX = part.FlipX;
        target.flipY = part.FlipY;
    }

    private static void FixSubMeshes(TMP_Text text)
    {
        if (text.havePropertiesChanged)
            text.ForceMeshUpdate();

        var main = text.GetComponent<MeshRenderer>();
        foreach (var subMesh in text.GetComponentsInChildren<TMP_SubMesh>(true))
        {
            var renderer = subMesh.GetComponent<MeshRenderer>();
            if (main != null && renderer != null)
            {
                renderer.sortingLayerID = main.sortingLayerID;
                renderer.sortingOrder = main.sortingOrder;
            }

            var source = subMesh.sharedMaterial;
            if (source == null || _unmaskedIds.Contains(source.GetInstanceID())) continue;

            if (!_unmaskedMaterials.TryGetValue(source.GetInstanceID(), out var copy) || copy == null)
            {
                copy = new Material(source);
                copy.hideFlags |= HideFlags.HideAndDontSave;
                copy.SetFloat("_StencilComp", 8f);
                _unmaskedMaterials[source.GetInstanceID()] = copy;
                _unmaskedIds.Add(copy.GetInstanceID());
            }
            subMesh.sharedMaterial = copy;
        }
    }

    private static void UnmaskBubble(ChatBubble bubble)
    {
        bubble.Background.material = new Material(Shader.Find("Sprites/Default"));
        bubble.Background.maskInteraction = SpriteMaskInteraction.None;
        UnmaskText(bubble.NameText);
        UnmaskText(bubble.TextArea);
    }

    private static void UnmaskText(TMP_Text text)
    {
        var material = text.fontMaterial;
        material.SetFloat("_StencilComp", 8f);
    }

    private static void LogBubble(ChatBubble bubble)
    {
        foreach (var renderer in bubble.GetComponentsInChildren<Renderer>(true))
        {
            var material = renderer.sharedMaterial;
            var sprite = renderer.TryCast<SpriteRenderer>();
            Log.LogInfo(
                $"Bubble {renderer.name}: active={renderer.gameObject.activeInHierarchy} enabled={renderer.enabled} " +
                $"layer={renderer.gameObject.layer} sorting={renderer.sortingLayerName}/{renderer.sortingOrder} " +
                $"z={renderer.transform.position.z} size={renderer.bounds.size.x}x{renderer.bounds.size.y} " +
                $"mask={(sprite != null ? sprite.maskInteraction.ToString() : "-")} " +
                $"alpha={(sprite != null ? sprite.color.a.ToString() : "-")} " +
                $"shader={(material != null ? material.shader.name : "none")} " +
                $"stencil={(material != null && material.HasProperty("_Stencil") ? material.GetFloat("_Stencil").ToString() : "-")} " +
                $"comp={(material != null && material.HasProperty("_StencilComp") ? material.GetFloat("_StencilComp").ToString() : "-")}");
        }
    }

    private void LayoutRoleBubbles()
    {
        foreach (var entry in _roleInfoEntries)
        {
            entry.Holder.SetActive(false);
            if (entry.DeleteButton != null)
                entry.DeleteButton.SetActive(false);
        }

        if (_activeTab != NoteTab.RoleInfo || !IsOpen || _scaleRoot == null || _panelInstance == null)
            return;

        _firstRoleBubble = Mathf.Clamp(_firstRoleBubble, 0, Mathf.Max(0, _roleInfoEntries.Count - 1));
        float top = _roleView.yMax;
        for (int i = _firstRoleBubble; i < _roleInfoEntries.Count; i++)
        {
            var entry = _roleInfoEntries[i];
            var holder = entry.Holder.transform;
            holder.SetParent(_scaleRoot, false);
            holder.localPosition = new Vector3(0f, 0f, -0.3f);
            holder.localScale = Vector3.one;
            entry.Holder.SetActive(true);
            PrepareRoleBubble(entry);

            var size = _scaleRoot.InverseTransformVector(entry.Bubble.Background.bounds.size);
            float scale = Mathf.Min(1f, Mathf.Min(_roleView.width / size.x, _roleView.height / size.y));
            float height = size.y * scale;
            if (i > _firstRoleBubble && top - height < _roleView.yMin)
            {
                entry.Holder.SetActive(false);
                break;
            }

            holder.localScale = Vector3.one * scale;
            var center = _scaleRoot.InverseTransformPoint(entry.Bubble.Background.bounds.center);
            holder.localPosition += new Vector3(_roleView.center.x - center.x, top - height * 0.5f - center.y, 0f);
            ShowDeleteButton(entry, top - 0.15f);
            top -= height + BubbleGap;
        }
    }

    private void ShowDeleteButton(RoleInfoEntry entry, float y)
    {
        var template = _panelInstance!.transform.Find("CloseButton");
        if (template == null) return;

        if (entry.DeleteButton == null)
        {
            entry.DeleteButton = Object.Instantiate(template.gameObject, _panelInstance.transform);
            entry.DeleteButton.name = "RoleInfoDeleteButton";
            var passiveButton = entry.DeleteButton.GetComponent<PassiveButton>();
            if (passiveButton != null)
            {
                passiveButton.OnClick = new Button.ButtonClickedEvent();
                var capturedEntry = entry;
                passiveButton.OnClick.AddListener((UnityAction)(() => RemoveRoleInfoEntry(capturedEntry)));
            }
            foreach (var renderer in entry.DeleteButton.GetComponentsInChildren<SpriteRenderer>(true))
                renderer.sprite = NotepadAssets.DeleteInfoSprite.LoadAsset();
            SetSortingOrderRecursively(entry.DeleteButton.transform, PanelSortingOrder + 3);
        }

        entry.DeleteButton.SetActive(true);
        entry.DeleteButton.transform.localPosition = new Vector3(_roleView.xMax + 0.22f, y, -0.4f);
        entry.DeleteButton.transform.localScale = Vector3.one * 0.3f;
    }

    private void ScrollRoleBubbles(float scroll)
    {
        int step = 0;
        if (scroll != 0f)
            step = scroll > 0f ? -1 : 1;

        float mouseY = Camera.main.ScreenToWorldPoint(Input.mousePosition).y;
        if (Input.GetMouseButton(0) && Mathf.Abs(mouseY - _dragY) >= DragStep)
        {
            step = mouseY > _dragY ? 1 : -1;
            _dragY = mouseY;
        }

        if (step == 0) return;
        _firstRoleBubble += step;
        LayoutRoleBubbles();
    }

    private void SlideIntoView()
    {
        if (_slideTime >= SlideDuration) return;
        if (_slideStarting)
        {
            _slideStarting = false;
            return;
        }
        _slideTime += Mathf.Min(Time.unscaledDeltaTime, 1f / 30f);
        float progress = Mathf.Clamp01(_slideTime / SlideDuration);
        float remaining = Mathf.Pow(1f - progress, 3f);
        transform.localPosition = GetWindowPosition() + Vector3.down * (SlideDistance * remaining);
    }

    private void LateUpdate()
    {
        if (_closing)
        {
            SlideOutOfView();
            return;
        }

        SlideIntoView();
        if (_activeTab != NoteTab.RoleInfo) return;

        foreach (var entry in _roleInfoEntries)
        {
            if (entry.Holder.activeSelf)
                FixBubbleLayers(entry);
        }

        if (!Input.GetMouseButtonDown(0)) return;

        foreach (var entry in _roleInfoEntries)
        {
            if (entry.Holder.activeSelf &&
                TMP_TextUtilities.FindIntersectingLink(entry.Bubble.TextArea, Input.mousePosition, Camera.main) >= 0)
            {
                CloseWindow();
                return;
            }
        }
    }

    private void RemoveRoleInfoEntry(RoleInfoEntry entry)
    {
        DestroyRoleInfoEntry(entry);
        _roleInfoEntries.Remove(entry);
        LayoutRoleBubbles();
    }

    private static void DestroyRoleInfoEntry(RoleInfoEntry entry)
    {
        if (entry.DeleteButton != null)
            Object.Destroy(entry.DeleteButton);
        foreach (var part in entry.Avatar)
        {
            if (part.Material != null)
                Object.Destroy(part.Material);
        }
        foreach (var material in entry.CleanMaterials.Values)
        {
            if (material != null)
                Object.Destroy(material);
        }
        Object.Destroy(entry.Holder);
    }

    private void ClearRoleInfoEntries()
    {
        foreach (var entry in _roleInfoEntries)
            DestroyRoleInfoEntry(entry);
        _roleInfoEntries.Clear();
        _firstRoleBubble = 0;
    }

    private void SwitchTab(NoteTab tab)
    {
        if (_activeTab == tab) return;
        _activeTab = tab;
        _cursorVisible = true;
        _cursorBlink = 0f;
        if (tab == NoteTab.RoleInfo)
            CloseTouchKeyboard();
        else
            OpenTouchKeyboard();
        UpdateTabVisuals();
        UpdateDisplay();
    }

    public static void ForceToFront() => _instance?.transform.SetAsLastSibling();

    private int GetLineCount(string text)
    {
        if (_displayTmp == null) return 1;
        string saved = _displayTmp.text;
        _displayTmp.text = text;
        _displayTmp.ForceMeshUpdate();
        int count = _displayTmp.textInfo.lineCount;
        _displayTmp.text = saved;
        return count;
    }

    private void Update()
    {
        if (!IsOpen) return;

        bool mouseDown     = Input.GetMouseButtonDown(0);
        bool leftArrow     = Input.GetKeyDown(KeyCode.LeftArrow);
        bool rightArrow    = Input.GetKeyDown(KeyCode.RightArrow);
        bool upArrow       = Input.GetKeyDown(KeyCode.UpArrow);
        bool downArrow     = Input.GetKeyDown(KeyCode.DownArrow);
        bool home          = Input.GetKeyDown(KeyCode.Home);
        bool end           = Input.GetKeyDown(KeyCode.End);
        bool backspace     = Input.GetKeyDown(KeyCode.Backspace);
        bool backspaceHeld = Input.GetKey(KeyCode.Backspace);
        bool delete        = Input.GetKeyDown(KeyCode.Delete);
        bool deleteHeld    = Input.GetKey(KeyCode.Delete);
        bool enter         = Input.GetKeyDown(KeyCode.Return) || Input.GetKeyDown(KeyCode.KeypadEnter);
        bool escape        = Input.GetKeyDown(KeyCode.Escape);
        float scroll       = Input.mouseScrollDelta.y;
        string typed       = Input.inputString;

        if (escape) { CloseWindow(); return; }

        if (mouseDown)
        {
            _dragY = Camera.main.ScreenToWorldPoint(Input.mousePosition).y;

            if (IsMouseOverManagedButton())
                return;

            Vector3 mouseWorld = Camera.main.ScreenToWorldPoint(Input.mousePosition);

            bool insideWindow;
            if (_backgroundRenderer != null)
            {
                insideWindow = _backgroundRenderer.bounds.Contains(
                    new Vector3(mouseWorld.x, mouseWorld.y, _backgroundRenderer.bounds.center.z));
            }
            else
            {
                Vector3 localClick = transform.InverseTransformPoint(mouseWorld);
                insideWindow = Mathf.Abs(localClick.x) < 2.1f && Mathf.Abs(localClick.y) < 1.9f;
            }

            if (insideWindow)
            {
                _focused = true;
                if (_activeTab == NoteTab.General)
                    PlaceCursorAtMouse();
            }
            else
            {
                _focused = false;
                return;
            }
        }

        if (_activeTab == NoteTab.RoleInfo)
        {
            ScrollRoleBubbles(scroll);
            return;
        }

        if (scroll != 0f)
        {
            _scrollRemainder += scroll;
            int scrollLines = Mathf.FloorToInt(Mathf.Abs(_scrollRemainder));
            if (scrollLines > 0)
            {
                _firstVisibleLine = Mathf.Max(
                    0,
                    _firstVisibleLine - (int)Mathf.Sign(_scrollRemainder) * scrollLines);
                _scrollRemainder -= Mathf.Sign(_scrollRemainder) * scrollLines;
                UpdateDisplay(false);
            }
        }

        if (!_focused) return;
        Input.ResetInputAxes();

        if (_touchKeyboard != null)
        {
            string keyboardText = _touchKeyboard.text ?? string.Empty;
            if (keyboardText != _content)
            {
                _content = keyboardText;
                _cursorPos = _content.Length;
                _cursorVisible = true;
                _cursorBlink = 0f;
                UpdateDisplay();
            }
        }

        if (_displayTmp != null)
            _displayTmp.color = GetTextColor();
        _cursorBlink += Time.deltaTime;
        if (_cursorBlink > 0.5f)
        {
            _cursorBlink   = 0f;
            _cursorVisible = !_cursorVisible;
            UpdateDisplay(false);
        }

        bool changed = false;

        if (leftArrow  && _cursorPos > 0)             { _cursorPos--; _cursorVisible = true; _cursorBlink = 0f; changed = true; }
        if (rightArrow && _cursorPos < _content.Length){ _cursorPos++; _cursorVisible = true; _cursorBlink = 0f; changed = true; }
        if (upArrow)   { MoveCursorVertical(-1); _cursorVisible = true; _cursorBlink = 0f; changed = true; }
        if (downArrow) { MoveCursorVertical( 1); _cursorVisible = true; _cursorBlink = 0f; changed = true; }

        if (home)
        {
            int start = _cursorPos;
            while (start > 0 && _content[start - 1] != '\n') start--;
            _cursorPos = start; changed = true;
        }
        if (end)
        {
            int endPos = _cursorPos;
            while (endPos < _content.Length && _content[endPos] != '\n') endPos++;
            _cursorPos = endPos; changed = true;
        }
        if (backspaceHeld)
        {
            _backspaceHeld += Time.deltaTime;
            bool doIt = backspace || (_backspaceHeld > HoldDelay &&
                        ((_backspaceHeld - HoldDelay) % HoldRepeat) < Time.deltaTime);
            if (doIt && _cursorPos > 0)
            {
                _content   = _content.Remove(_cursorPos - 1, 1);
                _cursorPos--;
                _cursorVisible = true; _cursorBlink = 0f; changed = true;
            }
        }
        else { _backspaceHeld = 0f; }
        if (deleteHeld)
        {
            _deleteHeld += Time.deltaTime;
            bool doIt = delete || (_deleteHeld > HoldDelay &&
                        ((_deleteHeld - HoldDelay) % HoldRepeat) < Time.deltaTime);
            if (doIt && _cursorPos < _content.Length)
            {
                _content   = _content.Remove(_cursorPos, 1);
                _cursorVisible = true; _cursorBlink = 0f; changed = true;
            }
        }
        else { _deleteHeld = 0f; }
        if (enter)
        {
            string newContent = _content.Insert(_cursorPos, "\n");
            _content = newContent;
            _cursorPos++;
            _cursorVisible = true; _cursorBlink = 0f; changed = true;
        }
        foreach (char c in typed)
        {
            if (c == '\b' || c == '\r' || c == '\n') continue;
            string newContent = _content.Insert(_cursorPos, c.ToString());
            _content = newContent;
            _cursorPos++;
            _cursorVisible = true; _cursorBlink = 0f; changed = true;
        }

        if (changed) UpdateDisplay();
    }

    private void MoveCursorVertical(int dir)
    {
        if (_displayTmp == null || _content.Length == 0) return;
        _displayTmp.text = _content;
        _displayTmp.ForceMeshUpdate();
        var info      = _displayTmp.textInfo;
        int lineCount = info.lineCount;
        if (lineCount <= 1) return;

        int curLine = 0;
        for (int i = 0; i < lineCount; i++)
        {
            int first = info.lineInfo[i].firstCharacterIndex;
            int last  = info.lineInfo[i].lastCharacterIndex;
            if (_cursorPos >= first && _cursorPos <= last) { curLine = i; break; }
        }

        int targetLine = Mathf.Clamp(curLine + dir, 0, lineCount - 1);
        int col    = _cursorPos - info.lineInfo[curLine].firstCharacterIndex;
        int newPos = info.lineInfo[targetLine].firstCharacterIndex
                   + Mathf.Min(col, info.lineInfo[targetLine].characterCount - 1);
        _cursorPos = Mathf.Clamp(newPos, 0, _content.Length);
    }

    private void PlaceCursorAtMouse()
    {
        if (_displayTmp == null) return;
        _displayTmp.text = _content;
        _displayTmp.ForceMeshUpdate();
        var info = _displayTmp.textInfo;
        if (info.characterCount == 0) { _cursorPos = 0; return; }

        Vector3 mouseWorld = Camera.main.ScreenToWorldPoint(Input.mousePosition);
        mouseWorld.z = _displayTmp.transform.position.z;
        Vector3 localMouse = _displayTmp.transform.InverseTransformPoint(mouseWorld);

        float minDist = float.MaxValue;
        int bestChar = 0;
        for (int i = 0; i < info.characterCount; i++)
        {
            var charInfo = info.characterInfo[i];
            if (!charInfo.isVisible) continue;
            Vector3 charCenter = (charInfo.bottomLeft + charInfo.topRight) * 0.5f;
            float dist = Vector2.Distance(localMouse, charCenter);
            if (dist < minDist)
            {
                minDist  = dist;
                bestChar = localMouse.x > charCenter.x ? i + 1 : i;
            }
        }
        int firstVisibleChar = GetLineStart(_content, _firstVisibleLine);
        _cursorPos = Mathf.Clamp(firstVisibleChar + bestChar, 0, _content.Length);
        _cursorVisible = true; _cursorBlink = 0f;
        UpdateDisplay();
    }

    private void UpdateDisplay(bool followCursor = true)
    {
        if (_displayTmp == null) return;

        int lineCount = GetLogicalLineCount(_content);
        if (followCursor)
            EnsureCursorVisible();
        _firstVisibleLine = Mathf.Clamp(_firstVisibleLine, 0, Mathf.Max(0, lineCount - MaxLines));

        int firstChar = GetLineStart(_content, _firstVisibleLine);
        int lastLine = Mathf.Min(lineCount, _firstVisibleLine + MaxLines);
        int lastChar = lastLine >= lineCount ? _content.Length : GetLineStart(_content, lastLine);
        string visibleContent = _content.Substring(firstChar, lastChar - firstChar);

        int cursorPos = Mathf.Clamp(_cursorPos, firstChar, lastChar);
        string display = visibleContent;
        if (_focused && _cursorVisible)
            display = display.Insert(cursorPos - firstChar, "|");
        display = RoleColorizer.Apply(display);
        display = ModifierColorizer.Apply(display);
        string? colorTag = GetPlainTextColorTag();
        if (colorTag != null)
            display = $"<color={colorTag}>{display}</color>";

        _displayTmp.text = display;
    }

    private bool IsMouseOverManagedButton()
    {
        Vector3 mouseWorld = Camera.main.ScreenToWorldPoint(Input.mousePosition);
        mouseWorld.z = transform.position.z;

        var buttons = new List<GameObject?> { _tabButton };
        foreach (var entry in _roleInfoEntries)
            buttons.Add(entry.DeleteButton);
        foreach (var button in buttons)
        {
            if (button == null || !button.activeSelf) continue;
            var renderer = button.GetComponentInChildren<SpriteRenderer>();
            if (renderer != null && renderer.bounds.Contains(mouseWorld))
                return true;
        }

        return false;
    }

    private void UpdateTabVisuals()
    {
        bool roleInfoActive = _activeTab == NoteTab.RoleInfo;
        SetTabButtonSprite(roleInfoActive);
        SetButtonLabel(
            _tabButton,
            "SWITCH",
            roleInfoActive ? RoleInfoTabLabelColor : GeneralTabLabelColor);
        if (_titleTmp != null)
            _titleTmp.text = roleInfoActive ? "Role Info" : "General Notes";
        if (_linesObject != null)
            _linesObject.SetActive(!roleInfoActive);
        if (_backgroundRenderer != null)
        {
            _generalBackgroundSprite ??= _backgroundRenderer.sprite;
            if (roleInfoActive && _roleInfoBackgroundSprite == null)
                _roleInfoBackgroundSprite = BackgroundRecolor.Create(_generalBackgroundSprite, RoleInfoBodyColor);
            _backgroundRenderer.sprite = roleInfoActive ? _roleInfoBackgroundSprite : _generalBackgroundSprite;
            _backgroundRenderer.color = _generalBackgroundColor;
        }
        if (_roleInfoLineOverlay != null)
            _roleInfoLineOverlay.SetActive(roleInfoActive);
        if (_displayTmp != null)
            _displayTmp.gameObject.SetActive(!roleInfoActive);
        LayoutRoleBubbles();
    }

    private void SetTabButtonSprite(bool roleInfoActive)
    {
        if (_tabButton == null) return;
        _generalTabSprite ??= NotepadAssets.GeneralTabSprite.LoadAsset();
        _roleInfoTabSprite ??= NotepadAssets.RolesTabSprite.LoadAsset();

        var sprite = roleInfoActive ? _roleInfoTabSprite : _generalTabSprite;
        if (sprite == null) return;
        foreach (var renderer in _tabButton.GetComponentsInChildren<SpriteRenderer>(true))
            renderer.sprite = sprite;
    }

    private static void SetButtonSprite(GameObject? button, bool active)
    {
        if (button == null) return;
        var sprite = active
            ? NotepadAssets.NotepadButtonActiveSprite.LoadAsset()
            : NotepadAssets.NotepadButtonSprite.LoadAsset();
        if (sprite == null) return;

        foreach (var renderer in button.GetComponentsInChildren<SpriteRenderer>(true))
            renderer.sprite = sprite;
    }

    private static void SetButtonLabel(GameObject? button, string label, Color color)
    {
        if (button == null) return;
        var labelObject = button.transform.Find("TabButtonLabel");
        var labelTmp = labelObject?.GetComponent<TextMeshPro>();
        if (labelTmp != null)
        {
            labelTmp.text = label;
            labelTmp.color = color;
        }
    }

    private GameObject? CreateSideButton(
        Transform template,
        string name,
        Vector3 localPosition,
        string label,
        UnityAction action)
    {
        var button = Object.Instantiate(template.gameObject, _panelInstance!.transform);
        button.name = name;
        button.transform.localPosition = localPosition;
        button.transform.localScale = Vector3.one * SideButtonScale;

        var passiveButton = button.GetComponent<PassiveButton>();
        if (passiveButton == null) return button;
        passiveButton.OnClick = new Button.ButtonClickedEvent();
        passiveButton.OnClick.AddListener(action);
        if (name == "TabButton")
            SetTabButtonSprite(_activeTab == NoteTab.RoleInfo);
        else
            SetButtonSprite(button, false);
        SetSortingOrderRecursively(button.transform, PanelSortingOrder + 3);

        var labelObject = new GameObject("TabButtonLabel");
        labelObject.transform.SetParent(button.transform, false);
        float buttonScale = button.transform.localScale.x;
        float inverseButtonScale = buttonScale != 0f ? 1f / buttonScale : 1f;
        labelObject.transform.localScale = new Vector3(inverseButtonScale, inverseButtonScale, 1f);
        labelObject.transform.localPosition =
            new Vector3(0f, SideButtonLabelYOffset * inverseButtonScale, -0.1f);
        labelObject.layer = button.layer;

        var labelTmp = labelObject.AddComponent<TextMeshPro>();
        labelTmp.text = label;
        labelTmp.fontSize = SideButtonLabelFontSize;
        labelTmp.fontSizeMin = SideButtonLabelFontSize;
        labelTmp.fontSizeMax = SideButtonLabelFontSize;
        labelTmp.alignment = TextAlignmentOptions.Center;
        labelTmp.enableWordWrapping = false;
        labelTmp.overflowMode = TextOverflowModes.Overflow;
        labelTmp.characterSpacing = 2f;
        labelTmp.color = Color.black;

        var vanillaButtonFont = HudManager.Instance?.KillButton?.buttonLabelText?.font;
        if (vanillaButtonFont != null)
            labelTmp.font = vanillaButtonFont;

        var labelMaterial = Object.Instantiate(labelTmp.fontMaterial);
        labelMaterial.EnableKeyword("OUTLINE_ON");
        labelMaterial.SetColor(ShaderUtilities.ID_OutlineColor, Color.white);
        labelMaterial.SetFloat(ShaderUtilities.ID_OutlineWidth, 0.15f);
        labelMaterial.SetFloat(ShaderUtilities.ID_FaceDilate, 0.20f);
        labelTmp.fontMaterial = labelMaterial;

        var buttonRenderer = button.GetComponentInChildren<SpriteRenderer>();
        if (buttonRenderer != null)
        {
            labelTmp.sortingLayerID = buttonRenderer.sortingLayerID;
        }
        labelTmp.sortingOrder = PanelSortingOrder + 4;
        labelTmp.rectTransform.sizeDelta = new Vector2(1.8f, 0.45f);

        return button;
    }

    private void CreateTabControls()
    {
        var template = _panelInstance?.transform.Find("CloseButton");
        if (template == null || _backgroundRenderer == null) return;

        var bounds = _backgroundRenderer.bounds;
        var localLeft = transform.InverseTransformPoint(
            new Vector3(bounds.min.x, bounds.center.y, bounds.center.z)).x;
        float buttonX = localLeft - 0.38f;
        float topY = transform.InverseTransformPoint(
            new Vector3(bounds.max.x, bounds.max.y, bounds.center.z)).y - 0.95f;

        _tabButton = CreateSideButton(
            template,
            "TabButton",
            new Vector3(buttonX, topY, -0.2f),
            "SWITCH",
            (UnityAction)(() => SwitchTab(
                _activeTab == NoteTab.General ? NoteTab.RoleInfo : NoteTab.General)));

        CreateRoleInfoLineOverlay(bounds);
        UpdateTabVisuals();
    }

    private void CreateRoleInfoLineOverlay(Bounds backgroundBounds)
    {
        var overlay = new GameObject("RoleInfoLineOverlay");
        overlay.transform.SetParent(_scaleRoot, false);
        overlay.transform.localPosition = transform.InverseTransformPoint(backgroundBounds.center);
        overlay.transform.localPosition = new Vector3(
            overlay.transform.localPosition.x,
            overlay.transform.localPosition.y,
            -0.05f);

        var renderer = overlay.AddComponent<SpriteRenderer>();
        renderer.sprite = Sprite.Create(
            Texture2D.whiteTexture,
            new Rect(0f, 0f, 1f, 1f),
            new Vector2(0.5f, 0.5f),
            1f);
        renderer.color = new Color(0.55f, 0.62f, 0.68f);
        renderer.sortingOrder = PanelSortingOrder + 1;
        overlay.transform.localScale = new Vector3(
            Mathf.Max(0.1f, backgroundBounds.size.x - 0.45f),
            Mathf.Max(0.1f, backgroundBounds.size.y - 0.45f),
            1f);
        _roleInfoLineOverlay = overlay;
    }

    private static int GetLineStart(string text, int line)
    {
        if (line <= 0) return 0;

        int currentLine = 0;
        for (int i = 0; i < text.Length; i++)
        {
            if (text[i] != '\n') continue;
            currentLine++;
            if (currentLine == line) return i + 1;
        }

        return text.Length;
    }

    private static int GetLogicalLineCount(string text)
    {
        int count = 1;
        for (int i = 0; i < text.Length; i++)
        {
            if (text[i] == '\n') count++;
        }
        return count;
    }

    private int GetCursorLine()
    {
        int line = 0;
        int cursor = Mathf.Clamp(_cursorPos, 0, _content.Length);
        for (int i = 0; i < cursor; i++)
        {
            if (_content[i] == '\n') line++;
        }
        return line;
    }

    private void EnsureCursorVisible()
    {
        int cursorLine = GetCursorLine();
        if (cursorLine < _firstVisibleLine)
            _firstVisibleLine = cursorLine;
        else if (cursorLine >= _firstVisibleLine + MaxLines)
            _firstVisibleLine = cursorLine - MaxLines + 1;
    }
    private static void SetLayerRecursively(GameObject go, int layer)
    {
        go.layer = layer;
        var t = go.transform;
        for (int i = 0; i < t.childCount; i++)
            SetLayerRecursively(t.GetChild(i).gameObject, layer);
    }
    private static void LogHierarchy(Transform t, string indent)
    {
        var comps = t.GetComponents<Component>();
        var names = new System.Text.StringBuilder();
        for (int i = 0; i < comps.Length; i++)
            names.Append(comps[i].GetType().Name).Append(", ");
        Log.LogInfo($"{indent}{t.name} [{names}]");
        for (int i = 0; i < t.childCount; i++)
            LogHierarchy(t.GetChild(i), indent + "  ");
    }
    private const int PanelSortingOrder = 1000;

    private static void SetSortingOrderRecursively(Transform t, int order)
    {
        var sr = t.GetComponent<SpriteRenderer>();
        if (sr != null) sr.sortingOrder = order;
        var mr = t.GetComponent<MeshRenderer>();
        if (mr != null) mr.sortingOrder = order;
        for (int i = 0; i < t.childCount; i++)
            SetSortingOrderRecursively(t.GetChild(i), order);
    }

    private static void ApplyOutline(TMP_Text tmp)
    {
        var mat = tmp.fontMaterial;
        mat.SetColor(ShaderUtilities.ID_OutlineColor, OutlineColor);
        mat.SetFloat(ShaderUtilities.ID_OutlineWidth, OutlineWidth);
        tmp.fontMaterial = mat;
        tmp.UpdateMeshPadding();
    }

    private static void ApplyOutlinesRecursively(Transform t)
    {
        var tmp3d = t.GetComponent<TextMeshPro>();
        if (tmp3d != null) ApplyOutline(tmp3d);
        var tmpUgui = t.GetComponent<TextMeshProUGUI>();
        if (tmpUgui != null) ApplyOutline(tmpUgui);
        for (int i = 0; i < t.childCount; i++)
            ApplyOutlinesRecursively(t.GetChild(i));
    }

    private void Start()
    {
        gameObject.layer = 5;

        var scaleRootGo = new GameObject("ScaleRoot");
        scaleRootGo.transform.SetParent(transform, false);
        scaleRootGo.layer = 5;
        _scaleRoot = scaleRootGo.transform;

        var prefab = NotepadAssets.Notepad.LoadAsset();
        if (prefab == null)
        {
            Log.LogError("Notepad prefab failed to load from the bundle!");
            return;
        }

        _panelInstance = Object.Instantiate(prefab, _scaleRoot);
        _panelInstance.name = "Panel";
        _panelInstance.transform.localPosition = Vector3.zero;
        _panelInstance.transform.localScale = Vector3.one;
        SetLayerRecursively(_panelInstance, 5);

        var textboxT = _panelInstance.transform.Find("Textbox");
        var linesT = textboxT != null ? textboxT.Find("Lines") : null;
        if (linesT != null)
            _linesObject = linesT.gameObject;

        LogHierarchy(_panelInstance.transform, "");

        var backgroundT = _panelInstance.transform.Find("Background");
        _backgroundRenderer = backgroundT != null ? backgroundT.GetComponent<SpriteRenderer>() : null;
        if (_backgroundRenderer != null)
            _generalBackgroundColor = _backgroundRenderer.color;
        var titleT = _panelInstance.transform.Find("Title");
        _titleTmp = titleT != null ? titleT.GetComponent<TextMeshPro>() : null;
        if (_titleTmp == null)
            Log.LogWarning("Notepad title text was not found in the bundle.");
        SetSortingOrderRecursively(_panelInstance.transform, PanelSortingOrder);
        ApplyOutlinesRecursively(_panelInstance.transform);
        var template = HudManager.Instance?.Chat?.freeChatField?.textArea;
        if (template == null)
        {
            Log.LogError("Chat template missing!");
        }
        else
        {
            var dispGo = Object.Instantiate(template.outputText.gameObject, _scaleRoot);
            dispGo.name  = "NoteText";
            dispGo.layer = 5;
            dispGo.transform.localScale = new Vector3(0.7f, 0.7f, 1f);

            _displayTmp = dispGo.GetComponent<TextMeshPro>();
            if (_displayTmp != null)
            {
                _displayTmp.fontSize            = 3.5f;
                _displayTmp.color               = GetTextColor();
                _displayTmp.enableWordWrapping   = true;
                _displayTmp.overflowMode         = TextOverflowModes.Overflow;
                _displayTmp.enableAutoSizing     = false;
                _displayTmp.alignment            = TextAlignmentOptions.TopLeft;
                _displayTmp.richText             = true;
                _displayTmp.text                 = "";
                _displayTmp.sortingOrder         = 1002;
                ApplyOutline(_displayTmp);

                var dispScale = dispGo.transform.localScale.y;
                _displayTmp.text = "A\nA";
                _displayTmp.ForceMeshUpdate();
                var naturalLineHeight = _displayTmp.textInfo.lineInfo[0].lineHeight;
                _displayTmp.lineSpacing = 1f;
                _displayTmp.m_lineHeight = naturalLineHeight;
                _displayTmp.m_lineSpacing = _displayTmp.lineSpacing;
                _displayTmp.m_lineOffset = _displayTmp.lineSpacing / 2f;
                _displayTmp.text = "";

                float textWidth = 3.5f;
                Vector3 textLocalPos = new Vector3(-1.8f, 1.0f - TextTopOffset, -0.1f);

                if (_backgroundRenderer != null)
                {
                    var b = _backgroundRenderer.bounds;
                    Vector3 topLeftWorld = new Vector3(b.min.x + TextPadding, b.max.y - TextPadding - TextTopOffset, b.center.z);
                    var localTopLeft = transform.InverseTransformPoint(topLeftWorld);
                    textLocalPos = new Vector3(localTopLeft.x, localTopLeft.y, -0.1f);
                    textWidth = b.size.x * TextWidthFrac;
                }

                dispGo.transform.localPosition = textLocalPos;

                var rt = _displayTmp.GetComponent<RectTransform>();
                if (rt != null)
                {
                    rt.pivot     = new Vector2(0f, 1f);
                    rt.sizeDelta = new Vector2(textWidth / dispGo.transform.localScale.x, 20f);
                }
            }
        }
        var closeButton = _panelInstance.transform.Find("CloseButton")?.GetComponent<PassiveButton>();
        if (closeButton != null)
        {
            closeButton.OnClick = new Button.ButtonClickedEvent();
            closeButton.OnClick.AddListener((UnityAction)CloseWindow);
        }

        if (_backgroundRenderer != null)
        {
            var bounds = _backgroundRenderer.bounds;
            var min = _scaleRoot.InverseTransformPoint(bounds.min);
            var max = _scaleRoot.InverseTransformPoint(bounds.max);
            _roleView = Rect.MinMaxRect(min.x + 0.2f, min.y + 0.25f, max.x - 0.5f, max.y - 0.65f);
        }

        CreateTabControls();

        UpdateDisplay();
        ApplyScale();
        LayoutRoleBubbles();
    }

    private void OnDestroy() => _instance = null;
}
