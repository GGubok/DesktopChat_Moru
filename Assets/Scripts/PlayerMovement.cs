using UnityEngine;
using UnityEngine.InputSystem;
using System.Runtime.InteropServices;

public class PlayerMovement : MonoBehaviour
{
#if UNITY_STANDALONE_WIN && !UNITY_EDITOR
    // 다른 창에서 타이핑해도 키가 눌렸는지 확인
    [DllImport("user32.dll")]
    private static extern short GetAsyncKeyState(int key);

    [StructLayout(LayoutKind.Sequential)]
    private struct MousePoint { public int x, y; }

    [DllImport("user32.dll")]
    private static extern bool GetCursorPos(out MousePoint point);
    // 지난 프레임에도 누르고 있던 키인지 기억
    private bool[] previousKeys = new bool[256];
#endif

    [Min(0.01f)] public float moveSpeed = 0.35f;
    public float leftLimit = -3f;
    public float rightLimit = 3f;
    [Min(0f)] public float minIdleTime = 1f;
    [Min(0f)] public float maxIdleTime = 3f;

    // 다른 PC에 보낼 현재 동작: 0 대기, 1 걷기, 2 망치질
    public int Motion => isActing ? 2 : (isResting ? 0 : 1);

    public float GroundY { get; private set; }
    public float CeilingY { get; private set; }
    public bool IsDragging => isDragging;
    public bool IsRemoteHeld => isRemoteHeld;
    private bool isRemoteHeld;
    private bool isDragging;
    private bool isFalling;
    private bool mouseWasDown;
    private float fallSpeed;
    private Vector3 dragOffset;

    private float actionTimer;
    // 마지막 키 입력 후 이 시간만큼 망치질을 유지한다.
    public float typingPause = 0.4f;
    private bool isActing;
    private int lastScreenWidth;
    private int lastScreenHeight;
    private RectInt lastWorkArea;
    private float targetX;
    private float idleTimer;
    private bool isResting;
    private SpriteRenderer spriteRenderer;
    private Animator animator;
    private Camera sceneCamera;
    private SteamLobby menu;
    private SteamChat chat;

    void Start()
    {
        spriteRenderer = GetComponent<SpriteRenderer>();
        animator = GetComponent<Animator>();
        sceneCamera = Camera.main;
        if (sceneCamera != null)
        {
            menu = sceneCamera.GetComponent<SteamLobby>();
            chat = sceneCamera.GetComponent<SteamChat>();
        }

        // 이전 크기에서 1.3배로 키움 (원본의 0.325배)
        transform.localScale = new Vector3(0.325f, 0.325f, 1f);
        FitToScreen();
        ChooseNewTarget();
    }

    void Update()
    {
        bool typed = WasKeyboardPressed();
        if (UpdateDragging()) return;
        if (isRemoteHeld) return;
        if (isFalling)
        {
            fallSpeed += 15f * Time.deltaTime;
            Vector3 fallPosition = transform.position;
            fallPosition.y = Mathf.MoveTowards(fallPosition.y, GroundY, fallSpeed * Time.deltaTime);
            transform.position = fallPosition;
            if (fallPosition.y == GroundY)
            {
                isFalling = false;
                BeginRest();
            }
            return;
        }

        if (typed)
        {
            actionTimer = typingPause;

            // 타이핑 시작 때만 재생. 매 키마다 처음으로 되감지 않음
            if (!isActing)
            {
                isActing = true;
                animator.Play("Action", 0, 0f);
            }
        }
        // 입력이 이어지면 타이머가 갱신되어 계속 제자리에서 망치질한다.
        if (isActing)
        {
            actionTimer -= Time.deltaTime;
            if (actionTimer <= 0f)
            {
                isActing = false;
                ChooseNewTarget();
            }
            return;
        }
        // 쉬는 동안에는 이동하지 않고 시간만 센다.
        if (isResting)
        {
            idleTimer -= Time.deltaTime;

            if (idleTimer <= 0f)
                ChooseNewTarget();

            return;
        }

        Vector3 position = transform.position;

        // 목표를 지나치지 않고 정확히 도착하도록 이동한다.
        position.x = Mathf.MoveTowards(
            position.x, targetX, moveSpeed * Time.deltaTime);

        transform.position = position;

        if (position.x == targetX)
            BeginRest();
    }

    void LateUpdate()
    {
        if (Screen.width != lastScreenWidth || Screen.height != lastScreenHeight
            || DesktopWindow.WorkArea != lastWorkArea)
            FitToScreen();
    }

    void FitToScreen()
    {
        Camera camera = sceneCamera;
        if (camera == null || spriteRenderer.sprite == null) return;
        RectInt area = DesktopWindow.WorkArea;
        float distance = transform.position.z - camera.transform.position.z;
        Sprite sprite = spriteRenderer.sprite;
        float halfWidth = sprite.rect.width / sprite.pixelsPerUnit * transform.localScale.x / 2f;

        // 양 끝에서 캐릭터가 잘리지 않게 여유를 둠
        leftLimit = camera.ScreenToWorldPoint(new Vector3(area.xMin + 8, 0, distance)).x + halfWidth;
        rightLimit = camera.ScreenToWorldPoint(new Vector3(area.xMax - 8, 0, distance)).x - halfWidth;
        rightLimit = Mathf.Max(leftLimit, rightLimit);
        Vector3 position = transform.position;
        position.x = Mathf.Clamp(position.x, leftLimit, rightLimit);
        float floor = camera.ScreenToWorldPoint(new Vector3(0, area.yMin + 8, distance)).y;
        // 원본 이미지 아래의 투명 여백 10픽셀은 발 높이에서 빼기
        float feetOffset = (sprite.pivot.y - 10f) / sprite.pixelsPerUnit * transform.localScale.y;
        GroundY = floor + feetOffset;
        float halfHeight = sprite.rect.height / sprite.pixelsPerUnit * transform.localScale.y / 2f;
        CeilingY = camera.ScreenToWorldPoint(new Vector3(0, area.yMax - 8, distance)).y - halfHeight;
        CeilingY = Mathf.Max(GroundY, CeilingY);
        if (!isDragging && !isFalling && !isRemoteHeld) position.y = GroundY;
        transform.position = position;
        targetX = Mathf.Clamp(targetX, leftLimit, rightLimit);
        lastScreenWidth = Screen.width;
        lastScreenHeight = Screen.height;
        lastWorkArea = area;
    }
    public static bool ReadPointer(out Vector2 pointer, out bool isDown)
    {
        pointer = Vector2.zero;
        isDown = false;
#if UNITY_STANDALONE_WIN && !UNITY_EDITOR
        if (!GetCursorPos(out MousePoint point)) return false;
        pointer = new Vector2(point.x, Screen.height - point.y);
        isDown = GetAsyncKeyState(1) < 0;
#else
        if (Mouse.current == null) return false;
        pointer = Mouse.current.position.ReadValue();
        isDown = Mouse.current.leftButton.isPressed;
#endif
        return true;
    }

    public void SetRemoteHeld(bool held, Vector2 position)
    {
        // 본인이 직접 잡고 있으면 다른 사람의 잡기보다 우선
        if (isDragging) return;
        if (held)
        {
            if (!isRemoteHeld) animator.Play("Idle", 0, 0f);
            isRemoteHeld = true;
            isFalling = false;
            isActing = false;
            isResting = true;
            transform.position = new Vector3(
                Mathf.Clamp(position.x, leftLimit, rightLimit),
                Mathf.Clamp(position.y, GroundY, CeilingY), transform.position.z);
        }
        else if (isRemoteHeld)
        {
            isRemoteHeld = false;
            fallSpeed = 0;
            isFalling = transform.position.y > GroundY;
            if (!isFalling) BeginRest();
        }
    }
    bool UpdateDragging()
    {
        Vector2 pointer;
        bool isDown;
        if (!ReadPointer(out pointer, out isDown)) return isDragging;
        bool pressed = isDown && !mouseWasDown;
        mouseWasDown = isDown;
        Camera camera = sceneCamera;
        if (camera == null) return false;
        float distance = transform.position.z - camera.transform.position.z;
        Vector3 world = camera.ScreenToWorldPoint(new Vector3(pointer.x, pointer.y, distance));

        if (!isDragging && pressed && Application.isFocused)
        {
            Bounds bounds = spriteRenderer.bounds;
            bool overUI = (menu != null && menu.IsPointerOverMenu(pointer))
                || (chat != null && chat.IsPointerOverChat(pointer));
            if (!overUI && world.x >= bounds.min.x && world.x <= bounds.max.x
                && world.y >= bounds.min.y && world.y <= bounds.max.y)
            {
                isRemoteHeld = false;
                isDragging = true;
                isFalling = false;
                isActing = false;
                isResting = true;
                dragOffset = transform.position - world;
                animator.Play("Idle", 0, 0f);
            }
        }
        if (!isDragging) return false;

        if (isDown)
        {
            Vector3 position = world + dragOffset;
            position.x = Mathf.Clamp(position.x, leftLimit, rightLimit);
            position.y = Mathf.Clamp(position.y, GroundY, CeilingY);
            transform.position = position;
            return true;
        }

        // 놓으면 아래로 내려오고, 도착한 뒤 다시 걷기
        isDragging = false;
        fallSpeed = 0;
        isFalling = transform.position.y > GroundY;
        if (!isFalling) BeginRest();
        return false;
    }
    bool WasKeyboardPressed()
    {
#if UNITY_STANDALONE_WIN && !UNITY_EDITOR
        bool pressed = false;

        // 1~6은 마우스 버튼이라 빼고 키보드만 확인
        for (int key = 8; key < 255; key++)
        {
            bool isDown = GetAsyncKeyState(key) < 0;

            // 안 누르던 키를 새로 누른 순간만 감지
            if (isDown && !previousKeys[key])
                pressed = true;

            previousKeys[key] = isDown;
        }

        return pressed;
#else
        // 에디터에서는 기존 유니티 입력으로 테스트
        if (Keyboard.current != null)
        {
            foreach (var key in Keyboard.current.allKeys)
            {
                if (key.wasPressedThisFrame)
                    return true;
            }
        }

        return false;
#endif
    }
    void ChooseNewTarget()
    {
        // 이동 범위 안에서 새로운 X 좌표를 고른다.
        targetX = Random.Range(leftLimit, rightLimit);
        isResting = false;

        // 목표가 현재 위치보다 왼쪽이면 그림을 뒤집는다.
        spriteRenderer.flipX = targetX < transform.position.x;
        animator.Play("Walk", 0, 0f);
    }

    void BeginRest()
    {
        isResting = true;
        idleTimer = Random.Range(minIdleTime, maxIdleTime);
        animator.Play("Idle", 0, 0f);
    }

    void OnValidate()
    {
        // Inspector에서 범위가 거꾸로 설정되지 않도록 한다.
        rightLimit = Mathf.Max(leftLimit, rightLimit);
        maxIdleTime = Mathf.Max(minIdleTime, maxIdleTime);
    }
}
