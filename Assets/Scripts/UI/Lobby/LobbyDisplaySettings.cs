using UnityEngine;
using UnityEngine.UI;
#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
#endif

namespace AuctionRemake.UI.Lobby
{
    /// <summary>开始界面和选场界面共用的显示设置，只有应用后才切换本机画面并保存偏好。</summary>
    public sealed class LobbyDisplaySettings : MonoBehaviour
    {
        private const string FullscreenKey = "Display.Fullscreen";
        private const string WindowWidthKey = "Display.WindowWidth";

        [SerializeField] private Button open;
        [SerializeField] private GameObject dialog;
        [SerializeField] private Button backdrop;
        [SerializeField] private Button fullscreen;
        [SerializeField] private Button windowed;
        [SerializeField] private Button hd;
        [SerializeField] private Button qhd;
        [SerializeField] private Text hint;
        [SerializeField] private Button cancel;
        [SerializeField] private Button apply;

        private bool useFullscreen;
        private bool useQhd;
        // 两个入口共享已应用的预览值，未提交的选项各自保留在面板中。
        private static (bool full, bool large) editorPreview = (true, false);

        /// <summary>首次启动沿用 Unity 默认值，之后在进入主界面前恢复已应用的桌面显示设置。</summary>
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        private static void Restore()
        {
            if (Application.isEditor)
            {
                editorPreview = (true, false);
                return;
            }
            if (Application.isMobilePlatform || !PlayerPrefs.HasKey(FullscreenKey)) return;
            SetDisplay(PlayerPrefs.GetInt(FullscreenKey) != 0, PlayerPrefs.GetInt(WindowWidthKey) == 2560);
        }

        /// <summary>绑定面板操作，移动端隐藏不适用的桌面窗口设置。</summary>
        private void Awake()
        {
            if (Application.isMobilePlatform)
            {
                gameObject.SetActive(false);
                return;
            }
            open.onClick.AddListener(Open);
            backdrop.onClick.AddListener(Close);
            cancel.onClick.AddListener(Close);
            apply.onClick.AddListener(Apply);
            fullscreen.onClick.AddListener(() => Select(true, useQhd));
            windowed.onClick.AddListener(() => Select(false, useQhd));
            hd.onClick.AddListener(() => Select(false, false));
            qhd.onClick.AddListener(() => Select(false, true));
        }

        /// <summary>重新打开时读取实际模式，保留上次选择的窗口尺寸。</summary>
        private void Open()
        {
            if (Application.isEditor)
                Select(editorPreview.full, editorPreview.large);
            else
                Select(Screen.fullScreen, PlayerPrefs.GetInt(WindowWidthKey, Screen.fullScreen ? 1920 : Screen.width) == 2560);
            dialog.SetActive(true);
        }

        /// <summary>刷新待应用的选项，全屏时锁定窗口尺寸。</summary>
        private void Select(bool full, bool large)
        {
            useFullscreen = full;
            useQhd = large;
            Highlight(fullscreen, full);
            Highlight(windowed, !full);
            hd.interactable = qhd.interactable = !full;
            Highlight(hd, !full && !large);
            Highlight(qhd, !full && large);
            hint.text = full ? "全屏使用当前显示器的桌面分辨率" : "窗口大小可能受桌面可用区域限制";
        }

        /// <summary>使用大厅金色标出选项，禁用时降低文字亮度。</summary>
        private static void Highlight(Button button, bool selected)
        {
            button.image.color = selected ? new Color32(250, 199, 75, 255) : new Color32(53, 51, 48, 255);
            button.GetComponentInChildren<Text>(true).color = selected ? new Color32(15, 15, 17, 255) :
                button.interactable ? new Color32(245, 242, 233, 255) : new Color32(145, 141, 133, 255);
        }

        /// <summary>提交本机设置，不改动联网资料或编辑器的游戏视图。</summary>
        private void Apply()
        {
            if (Application.isEditor)
                editorPreview = (useFullscreen, useQhd);
            else
            {
                SetDisplay(useFullscreen, useQhd);
                PlayerPrefs.SetInt(FullscreenKey, useFullscreen ? 1 : 0);
                PlayerPrefs.SetInt(WindowWidthKey, useQhd ? 2560 : 1920);
                PlayerPrefs.Save();
            }
            Close();
        }

        /// <summary>全屏匹配当前显示器，窗口使用选定的 16 比 9 尺寸。</summary>
        private static void SetDisplay(bool full, bool large)
        {
            var display = Screen.mainWindowDisplayInfo;
            var size = ResolutionFor(full, large, new Vector2Int(display.width, display.height));
            Screen.SetResolution(size.x, size.y, full ? FullScreenMode.FullScreenWindow : FullScreenMode.Windowed);
        }

        /// <summary>根据模式和窗口档位返回目标像素尺寸。</summary>
        public static Vector2Int ResolutionFor(bool full, bool large, Vector2Int desktop)
            => full ? desktop : large ? new Vector2Int(2560, 1440) : new Vector2Int(1920, 1080);

        /// <summary>按 Esc 放弃本次修改。</summary>
        private void Update()
        {
            if (!dialog.activeSelf) return;
#if ENABLE_INPUT_SYSTEM
            if (Keyboard.current?.escapeKey.wasPressedThisFrame == true) Close();
#else
            if (Input.GetKeyDown(KeyCode.Escape)) Close();
#endif
        }

        /// <summary>收起设置面板。</summary>
        private void Close() => dialog.SetActive(false);

        /// <summary>离开当前页面时关闭弹窗，避免返回后遮挡操作。</summary>
        private void OnDisable() => Close();
    }
}
