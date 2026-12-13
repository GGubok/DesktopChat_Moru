using System;
using System.Runtime.InteropServices;
using System.Text;
using Steamworks;
using UnityEngine;

public class SteamPeerSync : MonoBehaviour
{
    // 채널은 서로 다른 종류의 통신을 구분하는 번호
    private const int Channel = 731;
    private const float SendInterval = 0.05f;
    private const int MaxPacketSize = 512;

    [Serializable]
    public class CharacterState
    {
        public string room;
        public string session;
        public uint sequence;
        public float x;
        public float y;
        public bool flip;
        public int motion;
        public int character;
        public bool selfHeld;
        public bool grabPeer;
        public float grabX;
        public float grabY;
    }

    public GameObject RemotePlayer => remotePlayer;

    public string Status { get; private set; } = "방 참가 대기";
    private SteamLobby room;
    private Camera sceneCamera;
    private SteamChat chat;
    private CharacterAppearance remoteAppearance;
    private CSteamID localId;
    private string roomCode = "0";
    private float nextMemberCheck;
    // 송수신할 때 버퍼를 새로 만들지 않고 재사용
    private readonly byte[] sendBytes = new byte[MaxPacketSize];
    private readonly byte[] receiveBytes = new byte[MaxPacketSize];
    private readonly CharacterState outgoingState = new CharacterState();
    private IntPtr sendBuffer;
    private PlayerMovement localMovement;
    private SpriteRenderer localSprite;
    private CharacterAppearance localAppearance;
    private CSteamID currentLobby;
    private CSteamID peer;
    private Callback<SteamNetworkingMessagesSessionRequest_t> sessionRequest;
    private readonly IntPtr[] received = new IntPtr[16];
    private readonly string sessionId = Guid.NewGuid().ToString("N");
    private uint sequence;
    private uint lastSequence;
    private string peerSession;
    private float nextSend;
    private float lastReceived;
    private GameObject remotePlayer;
    private SpriteRenderer remoteSprite;
    private Animator remoteAnimator;
    private Vector3 targetPosition;
    private int remoteMotion = -1;
    private bool isPeerDragging;
    private bool peerMouseWasDown;
    private bool peerHeldByOwner;
    private Vector3 peerDragOffset;
    private Vector3 peerDragPosition;

    void Start()
    {
        room = GetComponent<SteamLobby>();
        chat = GetComponent<SteamChat>();
        sceneCamera = Camera.main;
        sendBuffer = Marshal.AllocHGlobal(MaxPacketSize);
        var player = GameObject.Find("Player");
        localMovement = player.GetComponent<PlayerMovement>();
        localSprite = player.GetComponent<SpriteRenderer>();
        localAppearance = player.GetComponent<CharacterAppearance>();
    }

    void Update()
    {
        if (room == null || !room.SteamReady) return;

        if (sessionRequest == null)
        {
            localId = SteamUser.GetSteamID();
            SteamNetworkingUtils.InitRelayNetworkAccess();
            sessionRequest = Callback<SteamNetworkingMessagesSessionRequest_t>.Create(OnSessionRequest);
        }

        // 나가거나 다른 방에 들어가면 이전 상대를 정리
        if (currentLobby != room.CurrentLobby)
        {
            ClearPeer();
            currentLobby = room.CurrentLobby;
            roomCode = currentLobby.m_SteamID.ToString();
            nextMemberCheck = 0;
        }

        // 참가자 목록은 초당 4번 확인하면 충분
        if (Time.unscaledTime >= nextMemberCheck)
        {
            nextMemberCheck = Time.unscaledTime + 0.25f;
            RefreshPeer();
        }
        ReceiveStates();
        UpdatePeerDragging();
        if (localMovement.IsRemoteHeld && Time.unscaledTime - lastReceived > 0.75f)
            localMovement.SetRemoteHeld(false, Vector2.zero);

        if (peer != CSteamID.Nil && Time.unscaledTime >= nextSend)
        {
            nextSend = Time.unscaledTime + SendInterval;
            SendState();
        }

        if (remotePlayer != null)
        {
            // 최근 위치를 향해 부드럽게 따라가기
            float amount = 1f - Mathf.Exp(-20f * Time.deltaTime);
            if (!isPeerDragging) remotePlayer.transform.position = Vector3.Lerp(
                remotePlayer.transform.position, targetPosition, amount);
            bool fresh = Time.unscaledTime - lastReceived < 5f;
            if (remotePlayer.activeSelf != fresh) remotePlayer.SetActive(fresh);
            Status = fresh ? "상대 캐릭터 수신 중" : "상대 데이터 대기 중";
        }
    }

    void RefreshPeer()
    {
        CSteamID found = CSteamID.Nil;
        if (currentLobby != CSteamID.Nil)
        {
            int count = SteamMatchmaking.GetNumLobbyMembers(currentLobby);
            CSteamID me = localId;
            for (int i = 0; i < count; i++)
            {
                CSteamID member = SteamMatchmaking.GetLobbyMemberByIndex(currentLobby, i);
                if (member != me) { found = member; break; }
            }
        }
        if (found != peer)
        {
            ClearPeer();
            peer = found;
            Status = peer == CSteamID.Nil ? "상대 참가 대기" : "상대 연결 중";
        }
    }

    void OnSessionRequest(SteamNetworkingMessagesSessionRequest_t request)
    {
        CSteamID sender = request.m_identityRemote.GetSteamID();
        // 현재 같은 방의 상대에게만 연결 허용
        // 방 참가 응답 직후 연결 요청이 먼저 도착할 수도 있음
        if (currentLobby != room.CurrentLobby)
        {
            ClearPeer();
            currentLobby = room.CurrentLobby;
            roomCode = currentLobby.m_SteamID.ToString();
            nextMemberCheck = 0;
        }
        RefreshPeer();
        if (peer != CSteamID.Nil && sender == peer)
        {
            var identity = request.m_identityRemote;
            SteamNetworkingMessages.AcceptSessionWithUser(ref identity);
        }
    }

    void SendState()
    {
        Vector3 position = localMovement.transform.position;
        var state = outgoingState;
        state.room = roomCode;
        state.session = sessionId;
        state.sequence = ++sequence;
        state.x = Mathf.InverseLerp(localMovement.leftLimit, localMovement.rightLimit, position.x);
        state.y = Mathf.InverseLerp(localMovement.GroundY, localMovement.CeilingY, position.y);
        state.flip = localSprite.flipX;
        state.motion = localMovement.Motion;
        state.character = localAppearance.Selected;
        state.selfHeld = localMovement.IsDragging;
        state.grabPeer = isPeerDragging;
        state.grabX = Mathf.InverseLerp(localMovement.leftLimit, localMovement.rightLimit, peerDragPosition.x);
        state.grabY = Mathf.InverseLerp(localMovement.GroundY, localMovement.CeilingY, peerDragPosition.y);

        string json = JsonUtility.ToJson(state);
        if (Encoding.UTF8.GetByteCount(json) > MaxPacketSize) return;
        int size = Encoding.UTF8.GetBytes(json, 0, json.Length, sendBytes, 0);
        Marshal.Copy(sendBytes, 0, sendBuffer, size);
        var identity = new SteamNetworkingIdentity();
        identity.SetSteamID(peer);
        // 위치는 곧 새 값이 오므로 오래된 패킷을 재전송하지 않음
        EResult result = SteamNetworkingMessages.SendMessageToUser(ref identity,
            sendBuffer, (uint)size, Constants.k_nSteamNetworkingSend_UnreliableNoNagle
                | Constants.k_nSteamNetworkingSend_AutoRestartBrokenSession, Channel);
        if (result != EResult.k_EResultOK) Status = "전송 대기: " + result;
    }
    void ReceiveStates()
    {
        int count = SteamNetworkingMessages.ReceiveMessagesOnChannel(Channel, received, received.Length);
        for (int i = 0; i < count; i++)
        {
            IntPtr pointer = received[i];
            try
            {
                var message = SteamNetworkingMessage_t.FromIntPtr(pointer);
                if (peer == CSteamID.Nil || message.m_identityPeer.GetSteamID() != peer
                    || message.m_cbSize <= 0 || message.m_cbSize > MaxPacketSize) continue;
                Marshal.Copy(message.m_pData, receiveBytes, 0, message.m_cbSize);
                var state = JsonUtility.FromJson<CharacterState>(Encoding.UTF8.GetString(receiveBytes, 0, message.m_cbSize));
                if (!IsValidState(state)) continue;
                if (state.session != peerSession)
                {
                    peerSession = state.session;
                    lastSequence = 0;
                }
                // 늦게 도착한 예전 위치는 무시
                if (state.sequence <= lastSequence) continue;
                lastSequence = state.sequence;
                ApplyState(state);
            }
            catch (ArgumentException) { }
            finally { SteamNetworkingMessage_t.Release(pointer); }
        }
    }

    bool IsValidState(CharacterState state)
    {
        return state != null && state.room == roomCode
            && !string.IsNullOrEmpty(state.session) && state.session.Length == 32
            && state.motion >= 0 && state.motion <= 2
            && state.character >= 0 && state.character <= 1
            && (!state.grabPeer || (!float.IsNaN(state.grabX) && !float.IsNaN(state.grabY)
                && state.grabX >= 0 && state.grabX <= 1 && state.grabY >= 0 && state.grabY <= 1))
            && !float.IsNaN(state.x) && !float.IsInfinity(state.x)
            && !float.IsNaN(state.y) && !float.IsInfinity(state.y)
            && state.x >= 0f && state.x <= 1f && state.y >= 0f && state.y <= 1f;
    }

    void ApplyState(CharacterState state)
    {
        peerHeldByOwner = state.selfHeld;
        if (peerHeldByOwner) isPeerDragging = false;
        Vector2 heldPosition = new Vector2(
            Mathf.Lerp(localMovement.leftLimit, localMovement.rightLimit, state.grabX),
            Mathf.Lerp(localMovement.GroundY, localMovement.CeilingY, state.grabY));
        localMovement.SetRemoteHeld(state.grabPeer, heldPosition);
        // 상대 해상도가 달라도 같은 비율의 가로 위치와 내 화면 하단에 표시
        targetPosition = new Vector3(
            Mathf.Lerp(localMovement.leftLimit, localMovement.rightLimit, state.x),
            Mathf.Lerp(localMovement.GroundY, localMovement.CeilingY, state.y), localMovement.transform.position.z);
        if (remotePlayer == null)
        {
            // 이미지는 복사해서 쓰되, 상대가 내 PC에서 자동 이동하지 않게 끔
            remotePlayer = Instantiate(localMovement.gameObject);
            remotePlayer.name = "RemotePlayer";
            remotePlayer.GetComponent<PlayerMovement>().enabled = false;
            remoteSprite = remotePlayer.GetComponent<SpriteRenderer>();
            remoteAnimator = remotePlayer.GetComponent<Animator>();
            remoteAppearance = remotePlayer.GetComponent<CharacterAppearance>();
            remoteSprite.sortingOrder = localSprite.sortingOrder + 1;
            remotePlayer.transform.position = targetPosition;
            Debug.Log("[SteamPeerSync] Receiving character from " + peer.m_SteamID);
        }
        if (!remotePlayer.activeSelf) remoteMotion = -1;
        remotePlayer.SetActive(true);
        var appearance = remoteAppearance;
        if (appearance.Selected != state.character)
        {
            appearance.Select(state.character);
            remoteMotion = -1;
        }
        remoteSprite.flipX = state.flip;
        // 같은 동작을 받았다고 매번 처음부터 재생하지 않음
        if (remoteMotion != state.motion)
        {
            string animationName = state.motion == 2 ? "Action" : (state.motion == 1 ? "Walk" : "Idle");
            remoteAnimator.Play(animationName, 0, 0f);
            remoteMotion = state.motion;
        }
        lastReceived = Time.unscaledTime;
    }

    void UpdatePeerDragging()
    {
        if (!PlayerMovement.ReadPointer(out Vector2 pointer, out bool down)) return;
        bool pressed = down && !peerMouseWasDown;
        peerMouseWasDown = down;
        if (remotePlayer == null || !remotePlayer.activeInHierarchy || peerHeldByOwner)
        {
            isPeerDragging = false;
            return;
        }
        Camera camera = sceneCamera;
        if (camera == null) return;
        float distance = remotePlayer.transform.position.z - camera.transform.position.z;
        Vector3 world = camera.ScreenToWorldPoint(new Vector3(pointer.x, pointer.y, distance));
        if (!isPeerDragging && pressed && Application.isFocused && !localMovement.IsDragging)
        {
            var menu = room;
            Bounds mine = localSprite.bounds;
            Bounds theirs = remoteSprite.bounds;
            bool overMine = world.x >= mine.min.x && world.x <= mine.max.x
                && world.y >= mine.min.y && world.y <= mine.max.y;
            bool overTheirs = world.x >= theirs.min.x && world.x <= theirs.max.x
                && world.y >= theirs.min.y && world.y <= theirs.max.y;
            if (!overMine && overTheirs && !menu.IsPointerOverMenu(pointer)
                && (chat == null || !chat.IsPointerOverChat(pointer)))
            {
                isPeerDragging = true;
                peerDragOffset = remotePlayer.transform.position - world;
                nextSend = 0;
            }
        }
        if (!isPeerDragging) return;
        if (!down)
        {
            isPeerDragging = false;
            nextSend = 0;
            return;
        }
        peerDragPosition = world + peerDragOffset;
        peerDragPosition.x = Mathf.Clamp(peerDragPosition.x, localMovement.leftLimit, localMovement.rightLimit);
        peerDragPosition.y = Mathf.Clamp(peerDragPosition.y, localMovement.GroundY, localMovement.CeilingY);
        remotePlayer.transform.position = peerDragPosition;
    }
    void ClearPeer()
    {
        isPeerDragging = false;
        peerHeldByOwner = false;
        if (localMovement != null) localMovement.SetRemoteHeld(false, Vector2.zero);
        if (peer != CSteamID.Nil)
        {
            var identity = new SteamNetworkingIdentity();
            identity.SetSteamID(peer);
            SteamNetworkingMessages.CloseSessionWithUser(ref identity);
        }
        if (remotePlayer != null) Destroy(remotePlayer);
        remotePlayer = null;
        peer = CSteamID.Nil;
        peerSession = null;
        lastSequence = 0;
        remoteMotion = -1;
        nextSend = 0f;
        Status = "방 참가 대기";
    }

    public void StopNetworking()
    {
        if (room != null && room.SteamReady) ClearPeer();
        sessionRequest?.Dispose();
        sessionRequest = null;
    }

    void OnDestroy()
    {
        StopNetworking();
        if (sendBuffer != IntPtr.Zero)
        {
            Marshal.FreeHGlobal(sendBuffer);
            sendBuffer = IntPtr.Zero;
        }
    }
}
