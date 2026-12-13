using System;
using System.Text;
using Steamworks;
using UnityEngine;
using UnityEngine.InputSystem;

public class SteamLobby : MonoBehaviour
{
    // 다른 480 테스트 게임의 방과 구분하기 위한 이름
    private const string Product = "DesktopChat_Moru";
    public const int ChatLimit = 20;
    public event Action<CSteamID, string> ChatReceived;
    private Callback<LobbyChatMsg_t> chatResult;
    private float nextChatTime;

    public bool SteamReady => steamReady;
    public CSteamID CurrentLobby => lobby;

    private CSteamID lobby;
    private bool steamReady;
    private bool busy;
    private float requestTime;
    private string status = "Steam 연결 중";
    private string roomNumber = "";
    private string playerName = "";

    private CallResult<LobbyCreated_t> createResult;
    private CallResult<LobbyEnter_t> joinResult;
    private SpriteRenderer playerSprite;
    private Camera sceneCamera;
    private bool menuOpen;
    private Rect menuRect = new Rect(20, 20, 400, 340);
    private Font menuFont;
    private SteamPeerSync sync;
    private SteamChat chat;
    private CharacterAppearance appearance;

    void Start()
    {
        sceneCamera = Camera.main;
        sync = GetComponent<SteamPeerSync>();
        chat = GetComponent<SteamChat>();
        var player = GameObject.Find("Player");
        if (player != null)
        {
            playerSprite = player.GetComponent<SpriteRenderer>();
            appearance = player.GetComponent<CharacterAppearance>();
        }
        menuFont = Font.CreateDynamicFontFromOSFont("Malgun Gothic", 16);

        // 테스트용 App ID. 이 프로그램에서만 적용됨
        Environment.SetEnvironmentVariable("SteamAppId", "480");
        Environment.SetEnvironmentVariable("SteamGameId", "480");
        try
        {
            steamReady = SteamAPI.InitEx(out string reason) == ESteamAPIInitResult.k_ESteamAPIInitResult_OK;
            if (!steamReady)
            {
                status = "Steam 연결 실패: " + reason;
                return;
            }
            playerName = SteamFriends.GetPersonaName();
            createResult = CallResult<LobbyCreated_t>.Create(OnRoomCreated);
            joinResult = CallResult<LobbyEnter_t>.Create(OnRoomJoined);
            chatResult = Callback<LobbyChatMsg_t>.Create(OnChatReceived);
            status = "Steam 연결됨: " + playerName;
            Debug.Log("[SteamLobby] Connected: " + playerName);
        }
        catch (Exception exception)
        {
            status = "Steam 초기화 실패: " + exception.Message;
            Debug.LogError("[SteamLobby] " + status);
        }
    }

    void Update()
    {
        // Steam의 응답 함수를 실행시켜 줌
        if (steamReady) SteamAPI.RunCallbacks();

        if (busy && Time.unscaledTime - requestTime > 20f)
        {
            busy = false;
            status = "응답 시간이 지났어. 다시 시도해 줘.";
        }

        // 별도 Collider 없이 캐릭터의 사각형 범위로 우클릭 확인
        if (Mouse.current != null && Mouse.current.rightButton.wasPressedThisFrame
            && playerSprite != null && sceneCamera != null)
        {
            Vector2 mouse = Mouse.current.position.ReadValue();
            Vector3 world = sceneCamera.ScreenToWorldPoint(new Vector3(mouse.x, mouse.y, 0));
            Bounds bounds = playerSprite.bounds;
            if (world.x >= bounds.min.x && world.x <= bounds.max.x
                && world.y >= bounds.min.y && world.y <= bounds.max.y)
            {
                menuRect.x = Mathf.Clamp(mouse.x, 0, Mathf.Max(0, Screen.width - menuRect.width));
                menuRect.y = Mathf.Clamp(Screen.height - mouse.y, 0, Mathf.Max(0, Screen.height - menuRect.height));
                menuOpen = !menuOpen;
            }
        }
    }

    void CreateRoom()
    {
        busy = true;
        requestTime = Time.unscaledTime;
        status = "방 만드는 중";
        createResult.Set(SteamMatchmaking.CreateLobby(ELobbyType.k_ELobbyTypeFriendsOnly, 2));
    }

    void OnRoomCreated(LobbyCreated_t result, bool failed)
    {
        // 시간 초과 뒤 늦게 방이 만들어졌다면 바로 나옴
        if (!busy)
        {
            if (!failed && result.m_eResult == EResult.k_EResultOK)
                SteamMatchmaking.LeaveLobby(new CSteamID(result.m_ulSteamIDLobby));
            return;
        }
        busy = false;
        if (failed || result.m_eResult != EResult.k_EResultOK)
        {
            status = "방 생성 실패: " + result.m_eResult;
            return;
        }
        lobby = new CSteamID(result.m_ulSteamIDLobby);
        SteamMatchmaking.SetLobbyData(lobby, "product", Product);
        SteamMatchmaking.SetLobbyData(lobby, "protocol", "6");
        roomNumber = lobby.m_SteamID.ToString();
        status = "방 생성 완료. 방 번호를 친구에게 보내줘.";
        Debug.Log("[SteamLobby] Created lobby: " + roomNumber);
    }

    void JoinRoom()
    {
        if (!ulong.TryParse(roomNumber.Trim(), out ulong id) || id == 0)
        {
            status = "올바른 방 번호를 입력해 줘.";
            return;
        }
        busy = true;
        requestTime = Time.unscaledTime;
        status = "방 참가 중";
        joinResult.Set(SteamMatchmaking.JoinLobby(new CSteamID(id)));
    }

    void OnRoomJoined(LobbyEnter_t result, bool failed)
    {
        var joinedLobby = new CSteamID(result.m_ulSteamIDLobby);
        bool entered = !failed && result.m_EChatRoomEnterResponse ==
            (uint)EChatRoomEnterResponse.k_EChatRoomEnterResponseSuccess;
        if (!busy)
        {
            if (entered) SteamMatchmaking.LeaveLobby(joinedLobby);
            return;
        }
        busy = false;
        if (!entered)
        {
            status = "방 참가 실패: " + (EChatRoomEnterResponse)result.m_EChatRoomEnterResponse;
            return;
        }
        if (SteamMatchmaking.GetLobbyData(joinedLobby, "product") != Product
            || SteamMatchmaking.GetLobbyData(joinedLobby, "protocol") != "6")
        {
            SteamMatchmaking.LeaveLobby(joinedLobby);
            status = "이 프로그램의 방이 아니야.";
            return;
        }
        lobby = joinedLobby;
        status = "방 참가 완료";
        Debug.Log("[SteamLobby] Joined lobby: " + lobby.m_SteamID);
    }

    public bool SendChat(string input)
    {
        if (!steamReady || lobby == CSteamID.Nil || Time.unscaledTime < nextChatTime)
            return false;

        string text = input.Trim();
        if (text.Length == 0 || text.Length > ChatLimit) return false;
        byte[] bytes = Encoding.UTF8.GetBytes(text);
        bool sent = SteamMatchmaking.SendLobbyChatMsg(lobby, bytes, bytes.Length);
        if (sent) nextChatTime = Time.unscaledTime + 0.3f;
        return sent;
    }

    void OnChatReceived(LobbyChatMsg_t result)
    {
        if (lobby == CSteamID.Nil || result.m_ulSteamIDLobby != lobby.m_SteamID) return;
        byte[] bytes = new byte[256];
        int size = SteamMatchmaking.GetLobbyChatEntry(lobby, (int)result.m_iChatID,
            out CSteamID sender, bytes, bytes.Length, out EChatEntryType entryType);
        if (size <= 0 || size > bytes.Length || entryType != EChatEntryType.k_EChatEntryTypeChatMsg)
            return;

        // 현재 방의 참가자가 보낸 채팅만 표시
        bool memberFound = false;
        int count = SteamMatchmaking.GetNumLobbyMembers(lobby);
        for (int i = 0; i < count; i++)
        {
            if (SteamMatchmaking.GetLobbyMemberByIndex(lobby, i) == sender)
                memberFound = true;
        }
        if (!memberFound) return;
        string text = Encoding.UTF8.GetString(bytes, 0, size).Trim();
        if (text.Length == 0 || text.Length > ChatLimit) return;
        ChatReceived?.Invoke(sender, text);
    }
    void LeaveRoom()
    {
        SteamMatchmaking.LeaveLobby(lobby);
        lobby = CSteamID.Nil;
        status = "방에서 나왔어.";
    }

    public bool IsPointerOverMenu(Vector2 pointer)
    {
        return menuOpen && menuRect.Contains(new Vector2(pointer.x, Screen.height - pointer.y));
    }
    void OnGUI()
    {
        if (!menuOpen) return;
        Font originalFont = GUI.skin.font;
        GUI.skin.font = menuFont;
        menuRect = GUILayout.Window(480, menuRect, DrawMenu, "캐릭터 메뉴");
        menuRect.y = Mathf.Clamp(menuRect.y, 0, Mathf.Max(0, Screen.height - menuRect.height - 8));
        GUI.skin.font = originalFont;
    }

    void DrawMenu(int windowId)
    {
        GUILayout.Label(status);
        if (sync != null) GUILayout.Label(sync.Status);
        if (appearance != null)
        {
            GUILayout.Label("캐릭터: " + (appearance.Selected == 0 ? "모루" : "하치와레"));
            GUILayout.BeginHorizontal();
            if (GUILayout.Button("모루")) appearance.Select(0);
            if (GUILayout.Button("하치와레")) appearance.Select(1);
            GUILayout.EndHorizontal();
        }
        if (steamReady)
        {
            if (lobby == CSteamID.Nil)
            {
                GUI.enabled = !busy;
                if (GUILayout.Button("방 만들기 (2인)")) CreateRoom();
                GUILayout.Label("친구에게 받은 방 번호");
                roomNumber = GUILayout.TextField(roomNumber, 20);
                if (GUILayout.Button("방 참가")) JoinRoom();
                GUI.enabled = true;
            }
            else
            {
                GUILayout.Label("방 번호");
                GUILayout.TextField(lobby.m_SteamID.ToString());
                if (GUILayout.Button("방 번호 복사"))
                    GUIUtility.systemCopyBuffer = lobby.m_SteamID.ToString();
                int count = SteamMatchmaking.GetNumLobbyMembers(lobby);
                GUILayout.Label("참가자 " + count + "/2");
                for (int i = 0; i < count; i++)
                {
                    CSteamID member = SteamMatchmaking.GetLobbyMemberByIndex(lobby, i);
                    GUILayout.Label("- " + SteamFriends.GetFriendPersonaName(member));
                }
                if (GUILayout.Button("채팅 열기")) chat.OpenChat();
                if (GUILayout.Button("방 나가기")) LeaveRoom();
            }
        }
        GUILayout.Space(10);
        if (GUILayout.Button("메뉴 닫기")) menuOpen = false;
        if (GUILayout.Button("프로그램 종료")) Application.Quit();
        GUI.DragWindow(new Rect(0, 0, 400, 22));
    }

    void OnDestroy()
    {
        if (menuFont != null) Destroy(menuFont);
        if (sync != null) sync.StopNetworking();
        if (!steamReady) return;
        if (lobby != CSteamID.Nil) SteamMatchmaking.LeaveLobby(lobby);
        createResult?.Dispose();
        joinResult?.Dispose();
        chatResult?.Dispose();
        steamReady = false;
        SteamAPI.Shutdown();
    }
}
