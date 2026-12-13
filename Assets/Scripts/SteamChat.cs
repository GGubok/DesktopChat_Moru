using System.Collections.Generic;
using Steamworks;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;

public class SteamChat : MonoBehaviour
{
    private SteamLobby room;
    private SteamPeerSync sync;
    private Camera sceneCamera;
    private SpriteRenderer localSprite;
    private GameObject cachedRemote;
    private SpriteRenderer remoteSprite;
    private CSteamID previousLobby;
    private bool chatOpen;
    private bool focusInput;
    private string input = "";
    private string notice = "";
    private string composition = "";
    private float compositionTime = -1f;
    private Keyboard keyboard;
    private readonly List<string> history = new List<string>();
    private Vector2 scroll;
    private Rect chatRect = new Rect(20, 20, 440, 340);
    private Font font;
    private Texture2D panel;
    private Texture2D smallBubble;
    private Texture2D normalBubble;
    private GUIStyle windowStyle;
    private GUIStyle textStyle;
    private GUIStyle bubbleStyle;
    private string myBubble = "";
    private string theirBubble = "";
    private float myBubbleUntil;
    private float theirBubbleUntil;

    void Start()
    {
        room = GetComponent<SteamLobby>();
        sync = GetComponent<SteamPeerSync>();
        sceneCamera = Camera.main;
        localSprite = GameObject.Find("Player").GetComponent<SpriteRenderer>();
        room.ChatReceived += ReceiveChat;
        font = Font.CreateDynamicFontFromOSFont("Malgun Gothic", 16);
        smallBubble = Resources.Load<Texture2D>("Chat/bubble-small-center");
        normalBubble = Resources.Load<Texture2D>("Chat/bubble-normal-center");
        panel = new Texture2D(1, 1);
        panel.SetPixel(0, 0, new Color(0.12f, 0.14f, 0.17f, 1f));
        panel.Apply();
        keyboard = Keyboard.current;
        if (keyboard != null) keyboard.onIMECompositionChange += OnComposition;
    }

    void Update()
    {
        // 방을 바꾸면 이전 대화와 말풍선 정리
        if (previousLobby != room.CurrentLobby)
        {
            previousLobby = room.CurrentLobby;
            history.Clear();
            myBubble = theirBubble = input = notice = "";
            if (previousLobby == CSteamID.Nil) chatOpen = false;
        }
    }

    public void OpenChat()
    {
        chatOpen = true;
        focusInput = true;
        chatRect.x = Mathf.Clamp(20, 0, Mathf.Max(0, Screen.width - chatRect.width));
        chatRect.y = Mathf.Max(0, Screen.height - chatRect.height - 30);
        if (keyboard != null) keyboard.SetIMEEnabled(true);
    }

    void OnComposition(IMECompositionString value)
    {
        composition = value.ToString();
        compositionTime = Time.unscaledTime;
    }

    void ReceiveChat(CSteamID sender, string text)
    {
        string name = SteamFriends.GetFriendPersonaName(sender);
        history.Add(name + ": " + text);
        if (history.Count > 30) history.RemoveAt(0);
        scroll.y = float.MaxValue;

        // 내가 보낸 채팅도 Steam의 수신 응답으로 한 번만 표시
        if (sender == SteamUser.GetSteamID())
        {
            myBubble = text;
            myBubbleUntil = Time.unscaledTime + 6f;
        }
        else
        {
            theirBubble = text;
            theirBubbleUntil = Time.unscaledTime + 6f;
        }
    }

    void SendMessage()
    {
        if (input.Trim().Length == 0) return;
        if (room.SendChat(input))
        {
            input = "";
            notice = "";
            focusInput = true;
        }
        else notice = "전송하지 못했어. 잠시 후 다시 눌러줘.";
    }

    public bool IsPointerOverChat(Vector2 pointer)
    {
        return chatOpen && chatRect.Contains(new Vector2(pointer.x, Screen.height - pointer.y));
    }
    void OnGUI()
    {
        if (windowStyle == null)
        {
            windowStyle = new GUIStyle(GUI.skin.window);
            windowStyle.normal.background = panel;
            windowStyle.onNormal.background = panel;
            windowStyle.font = font;
            windowStyle.normal.textColor = Color.white;
            windowStyle.onNormal.textColor = Color.white;
            textStyle = new GUIStyle(GUI.skin.label);
            textStyle.font = font;
            textStyle.fontSize = 16;
            textStyle.wordWrap = true;
            textStyle.richText = false;
            textStyle.normal.textColor = Color.white;
            bubbleStyle = new GUIStyle(textStyle);
            bubbleStyle.alignment = TextAnchor.MiddleCenter;
            bubbleStyle.normal.textColor = new Color(0.15f, 0.15f, 0.15f);
        }

        DrawBubble(localSprite, myBubble, myBubbleUntil);
        GameObject remote = sync != null ? sync.RemotePlayer : null;
        if (cachedRemote != remote)
        {
            cachedRemote = remote;
            remoteSprite = remote != null ? remote.GetComponent<SpriteRenderer>() : null;
        }
        DrawBubble(remoteSprite, theirBubble, theirBubbleUntil);
        if (!chatOpen || room.CurrentLobby == CSteamID.Nil) return;
        Font originalFont = GUI.skin.font;
        GUI.skin.font = font;
        chatRect = GUILayout.Window(481, chatRect, DrawChat, "채팅", windowStyle);
        GUI.skin.font = originalFont;
        if (focusInput && Event.current.type == EventType.Repaint)
        {
            GUI.FocusControl("ChatInput");
            focusInput = false;
        }
    }

    void DrawChat(int windowId)
    {
        scroll = GUILayout.BeginScrollView(scroll, GUILayout.Height(190));
        foreach (string line in history) GUILayout.Label(line, textStyle);
        GUILayout.EndScrollView();
        GUI.SetNextControlName("ChatInput");
        input = GUILayout.TextField(input, SteamLobby.ChatLimit, GUILayout.Height(30));
        GUILayout.Label(input.Length + " / " + SteamLobby.ChatLimit, textStyle);

        // 한글 조합을 확정하는 Enter는 전송으로 처리하지 않음
        Event keyEvent = Event.current;
        if (keyEvent.type == EventType.KeyDown
            && (keyEvent.keyCode == KeyCode.Return || keyEvent.keyCode == KeyCode.KeypadEnter)
            && GUI.GetNameOfFocusedControl() == "ChatInput"
            && composition.Length == 0 && Time.unscaledTime - compositionTime > 0.1f)
        {
            SendMessage();
            keyEvent.Use();
        }

        GUILayout.BeginHorizontal();
        GUI.enabled = composition.Length == 0;
        if (GUILayout.Button("전송")) SendMessage();
        GUI.enabled = true;
        if (GUILayout.Button("닫기")) chatOpen = false;
        GUILayout.EndHorizontal();
        if (notice.Length > 0) GUILayout.Label(notice, textStyle);
        GUI.DragWindow(new Rect(0, 0, 440, 22));
    }

    void DrawBubble(SpriteRenderer character, string text, float until)
    {
        if (character == null || !character.gameObject.activeInHierarchy || text.Length == 0
            || Time.unscaledTime >= until || sceneCamera == null) return;
        bool small = text.Length <= 8;
        Texture2D image = small ? smallBubble : normalBubble;
        if (image == null) return;
        float scale = 0.6f;
        float width = (small ? 224 : 320) * scale;
        float height = (small ? 88 : 120) * scale;
        Sprite sprite = character.sprite;
        if (sprite == null) return;
        // 원본 그림 위의 빈 여백을 빼고 실제 머리 가까이에 붙이기
        float topPadding = sprite.name.StartsWith("hachi_") ? 38f : (sprite.name.Contains("action") ? 51f : 65f);
        float headOffset = (sprite.rect.height - sprite.pivot.y - topPadding) / sprite.pixelsPerUnit;
        Vector3 headWorld = character.transform.TransformPoint(new Vector3(0, headOffset, 0));
        Vector3 head = sceneCamera.WorldToScreenPoint(headWorld);
        Rect box = new Rect(
            Mathf.Clamp(head.x - width / 2, 0, Mathf.Max(0, Screen.width - width)),
            Mathf.Clamp(Screen.height - head.y - height - 2, 0, Mathf.Max(0, Screen.height - height)),
            width, height);
        GUI.DrawTexture(box, image, ScaleMode.StretchToFill, true);
        bubbleStyle.fontSize = 12;
        GUI.Label(new Rect(box.x + 18 * scale, box.y + 14 * scale,
            width - 36 * scale, height - 42 * scale), text, bubbleStyle);
    }
    void OnDestroy()
    {
        if (room != null) room.ChatReceived -= ReceiveChat;
        if (keyboard != null) keyboard.onIMECompositionChange -= OnComposition;
        if (panel != null) Destroy(panel);
        if (font != null) Destroy(font);
    }
}
