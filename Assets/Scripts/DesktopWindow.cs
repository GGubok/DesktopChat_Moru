using System;
using System.Collections;
using System.Runtime.InteropServices;
using UnityEngine;

public class DesktopWindow : MonoBehaviour
{
    // 화면 왼쪽 아래를 기준으로 한 작업 표시줄 제외 영역
    private static RectInt workArea;
    public static RectInt WorkArea => workArea.width > 0
        ? workArea : new RectInt(0, 0, Screen.width, Screen.height);
// 윈도우 빌드에서만 사용. 에디터 창에는 적용 안 함
#if UNITY_STANDALONE_WIN && !UNITY_EDITOR
    // user32.dll에 있는 윈도우 함수를 가져와서 사용
    // extern은 함수 내용이 외부에 있다는 뜻
    // window는 어떤 창인지 구분하는 값(창 핸들)

    // 기존 창 설정 가져오기
    // index로 일반 설정인지 확장 설정인지 선택
    [DllImport("user32.dll")]
    private static extern int GetWindowLong(IntPtr window, int index);

    // 창 설정 바꾸기. 테두리 제거할 때 사용
    // value에 바꿀 설정을 넣음
    [DllImport("user32.dll")]
    private static extern int SetWindowLong(IntPtr window, int index, int value);

    // 배경색 중 자홍색만 투명하게 처리
    // colorKey: 투명하게 할 색 / flags: 투명 처리 방식
    // alpha는 창 전체 투명도인데 지금 방식에서는 안 씀
    [DllImport("user32.dll")]
    private static extern bool SetLayeredWindowAttributes(
        IntPtr window, uint colorKey, byte alpha, uint flags);

    // 창 위치랑 크기 설정. 다른 창보다 위에 보이게 하는 것도 여기서 처리
    // order: 창의 앞뒤 순서 / x, y: 위치 / width, height: 크기
    // flags는 포커스 유지 같은 추가 옵션
    [DllImport("user32.dll")]
    private static extern bool SetWindowPos(
        IntPtr window, IntPtr order, int x, int y, int width, int height, uint flags);

    // 주 모니터 크기 가져오기. 0은 가로, 1은 세로 (픽셀)
    [DllImport("user32.dll")]
    private static extern int GetSystemMetrics(int index);

    [StructLayout(LayoutKind.Sequential)]
    private struct WindowsRect
    {
        public int left, top, right, bottom;
    }

    // 작업 표시줄을 뺀 바탕화면 영역 가져오기
    [DllImport("user32.dll")]
    private static extern bool SystemParametersInfo(uint action, uint parameter,
        out WindowsRect rectangle, uint flags);
    private const int GWL_STYLE = -16;
    private const int GWL_EXSTYLE = -20;
    private const int WS_EX_LAYERED = 0x00080000;
    private const uint LWA_COLORKEY = 1;

    IEnumerator Start()
    {
        Application.runInBackground = true;
        // 바탕화면 캐릭터는 초당 60프레임이면 충분
        QualitySettings.vSyncCount = 0;
        Application.targetFrameRate = 60;

        // 화면 전체를 덮는 일반 창을 만든다.
        int width = GetSystemMetrics(0);
        int height = GetSystemMetrics(1);
        if (SystemParametersInfo(0x0030, 0, out WindowsRect area, 0))
            workArea = new RectInt(area.left, height - area.bottom,
                area.right - area.left, area.bottom - area.top);
        else workArea = new RectInt(0, 0, width, height);
        Screen.SetResolution(width, height, FullScreenMode.Windowed);
        yield return new WaitForSecondsRealtime(0.5f);

        // 현재 프로그램의 창을 찾는다.
        IntPtr window;
        using (var process = System.Diagnostics.Process.GetCurrentProcess())
        {
            process.Refresh();
            window = process.MainWindowHandle;
        }
        if (window == IntPtr.Zero)
        {
            Debug.LogError("Desktop window was not found.");
            yield break;
        }

        // 카메라 배경을 자홍색으로 칠한다. HDR은 사용하지 않는다.
        Camera camera = GetComponent<Camera>();
        camera.clearFlags = CameraClearFlags.SolidColor;
        camera.backgroundColor = new Color(1f, 0f, 1f, 1f);
        camera.allowHDR = false;
        camera.allowMSAA = false;

        // 제목 표시줄과 창 테두리를 제거한다.
        int style = GetWindowLong(window, GWL_STYLE);
        SetWindowLong(window, GWL_STYLE,
            (style & ~0x00CF0000) | unchecked((int)0x80000000));

        // 자홍색 부분만 투명하게 만든다. 캐릭터는 그대로 보인다.
        int extendedStyle = GetWindowLong(window, GWL_EXSTYLE);
        SetWindowLong(window, GWL_EXSTYLE, extendedStyle | WS_EX_LAYERED);
        if (!SetLayeredWindowAttributes(window, 0x00FF00FF, 255, LWA_COLORKEY))
            Debug.LogError("Desktop transparency setup failed.");

        // 다른 창 위에 표시한다. 키보드 포커스는 강제로 가져오지 않는다.
        SetWindowPos(window, new IntPtr(-1), 0, 0, width, height, 0x0070);
    }
#endif
}
