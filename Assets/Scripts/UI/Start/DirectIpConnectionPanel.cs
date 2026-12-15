using AuctionRemake.Data;
using AuctionRemake.UI.Start;
using UnityEngine;
using UnityEngine.UI;

namespace AuctionRemake.Networking
{
    /// <summary>处理开始页的房间连接与选场次页的成员显示。</summary>
    [DisallowMultipleComponent]
    public sealed class DirectIpConnectionPanel : MonoBehaviour
    {
        /// <summary>房间列表单个席位的两行视图引用：第一行为编号与昵称，第二行为身份或状态信息。</summary>
        [System.Serializable]
        private struct MemberSlotView
        {
            public Text index;
            public Text name;
            public Text info;
        }

        private static readonly Color HostPrimaryColor = new(1f, 0.86f, 0.19f);
        private static readonly Color HostInfoColor = new(0.92f, 0.80f, 0.36f);
        private static readonly Color ReadyInfoColor = new(0.45f, 0.90f, 0.58f);
        private static readonly Color LocalInfoColor = new(0.82f, 0.86f, 0.90f);
        private static readonly Color MemberInfoColor = new(0.64f, 0.68f, 0.73f);
        private static readonly Color EmptyIndexColor = new(0.55f, 0.57f, 0.60f);
        private static readonly Color EmptyNameColor = new(0.61f, 0.63f, 0.65f);
        private static readonly Color EmptyInfoColor = new(0.48f, 0.50f, 0.53f);

        private DirectIpConnectionEntry connection;
        private SteamConnectionEntry steam;
        private ConnectionModePanel modes;
        private SteamConnectionForm steamForm;
        private DirectIpCopyMenu directIpCopyMenu;
        private bool steamMode;
        private string lastLobby = "";
        private AuctionRoom room;
        [SerializeField] private MemberSlotView[] memberSlots;
        [SerializeField] private Button copyButton;
        [SerializeField] private InputField nickname;
        private PlayerSaveService saves;
        [SerializeField] private InputField address;
        [SerializeField] private InputField port;
        [SerializeField] private Button hostButton;
        [SerializeField] private Button joinButton;
        [SerializeField] private Button disconnectButton;
        [SerializeField] private Text status;
        [SerializeField] private Text error;

        [SerializeField] private GameObject menu;
        [SerializeField] private GameObject form;
        [SerializeField] private Text heading;
        [SerializeField] private Text hint;
        [SerializeField] private Text roomAddress;
        [SerializeField] private Text menuError;
        private string localAddress;
        private string remoteAddress = "";
        private string connectedEndpoint = "";
        private bool creating;
        private NetworkSession session;
        private string inputError;

        /// <summary>由主场景装配根在面板首次启用前注入两种入口与房间。</summary>
        internal void Initialize(DirectIpConnectionEntry entry, SteamConnectionEntry steamEntry, AuctionRoom auctionRoom, PlayerSaveService saveService)
        {
            saves = saveService;
            nickname.characterLimit = PlayerSaveData.NicknameLimit;
            nickname.SetTextWithoutNotify(saves.Data.nickname);
            connection = entry;
            steam = steamEntry;
            modes = GetComponentInChildren<ConnectionModePanel>(true);
            modes.Initialize(steam.CheckSteam);
            steamForm = new SteamConnectionForm(address, port, copyButton, disconnectButton, roomAddress, steam);
            directIpCopyMenu = new DirectIpCopyMenu(copyButton, roomAddress);
            session = entry.Session;
            room = auctionRoom;
        }

        /// <summary>订阅会话变化和面板操作，并显示当前状态。</summary>
        private void OnEnable()
        {
            // 先绑定操作，再处理与网络无关的视图，避免局部初始化失败造成按钮失效。
            hostButton.onClick.AddListener(Host);
            joinButton.onClick.AddListener(Join);
            nickname.onEndEdit.AddListener(SaveName);
            foreach (var slot in memberSlots)
            {
                ConfigureSingleLineFit(slot.name, 10);
                ConfigureSingleLineFit(slot.info, 10);
            }
            address.characterLimit = 32;
            ConfigureInputCaret(nickname);
            ConfigureInputCaret(address);
            ConfigureInputCaret(port);
            session.Changed += Refresh;
            steam.Changed += Refresh;
            steam.Invitation += AcceptInvitation;
            room.Changed += Refresh;
            copyButton.onClick.AddListener(CopyAddress);
            disconnectButton.onClick.AddListener(session.Stop);
            Refresh();
        }

        /// <summary>在 InputField 生成光标后立即将其移出不透明底板 InnerFill 之下。</summary>
        private void LateUpdate()
        {
            EnsureCaretAboveInnerFill(nickname);
            EnsureCaretAboveInnerFill(address);
            EnsureCaretAboveInnerFill(port);
        }

        /// <summary>统一加粗输入框光标并显式设置高对比度浅暖白色，避免缩放画布下光标过细。</summary>
        private static void ConfigureInputCaret(InputField field)
        {
            if (field == null) return;
            field.caretWidth = Mathf.Max(2, field.caretWidth);
            field.customCaretColor = true;
            field.caretColor = new Color(0.99f, 0.965f, 0.9f, 1f);
        }

        /// <summary>将 Unity 自动插在首位的 Input Caret 移至 InnerFill 之后、文本之前，防止光标与选区被底板遮挡。</summary>
        private static void EnsureCaretAboveInnerFill(InputField field)
        {
            if (field == null || !field.isActiveAndEnabled) return;
            Transform root = field.transform;
            if (root.childCount < 2) return;
            Transform first = root.GetChild(0);
            if (!first.name.EndsWith(" Input Caret")) return;
            Transform innerFill = root.Find("InnerFill");
            if (innerFill != null)
                first.SetSiblingIndex(innerFill.GetSiblingIndex());
        }

        /// <summary>移除监听，使面板可以安全地停用和重新显示。</summary>
        private void OnDisable()
        {
            directIpCopyMenu?.Close(restoreLabel: false);
            nickname.onEndEdit.RemoveListener(SaveName);
            session.Changed -= Refresh;
            steam.Changed -= Refresh;
            steam.Invitation -= AcceptInvitation;
            room.Changed -= Refresh;
            copyButton.onClick.RemoveListener(CopyAddress);
            hostButton.onClick.RemoveListener(Host);
            joinButton.onClick.RemoveListener(Join);
            disconnectButton.onClick.RemoveListener(session.Stop);
        }

        /// <summary>提交昵称后回显清理后的文本，所有连接方式共用同一份存档。</summary>
        private void SaveName(string value)
        {
            saves.SetNickname(value);
            nickname.SetTextWithoutNotify(saves.Data.nickname);
        }

        /// <summary>切换创建与加入表单，分别保存本机和远端地址。</summary>
        public void OpenForm(bool host)
        {
            if (session.State != NetworkSessionState.Offline || steam.Busy) return;
            SaveName(nickname.text);
            steamMode = modes.SelectedMode == ConnectionModeOption.SteamTest;
            creating = host;
            heading.text = host ? "创建房间" : "加入房间";
            hint.text = host ? "默认 0.0.0.0 监听全部网卡，建房后可下拉复制可连 IP。" : "输入或直接粘贴房主地址（IP:端口，省略端口默认 7777）。";
            inputError = null;
            hostButton.interactable = joinButton.interactable = true;
            if (!steamMode && host && string.IsNullOrEmpty(localAddress))
                localAddress = DirectIpCandidateResolver.AnyListenAddress;
            steamForm.Show(steamMode, host);
            address.text = steamMode ? (host ? "" : lastLobby) : host ? localAddress : remoteAddress;
            if (steamMode)
            {
                heading.text = host ? "创建 Steam 房间" : "加入 Steam 房间";
                hint.text = host ? "最多 4 人，创建后可复制房间号或邀请好友。" : "粘贴房主分享的 Steam 房间号即可加入。";
            }
            hostButton.gameObject.SetActive(host);
            joinButton.gameObject.SetActive(!host);
            menu.SetActive(false);
            form.SetActive(true);
            error.text = steamMode ? steam.CheckSteam() ?? "" : "";
            if (steamMode) Debug.Log($"[Steam] Form opened. host={host}, ready={error.text.Length == 0}");
        }

        /// <summary>在空闲时接收已确认的 Steam 邀请，走相同的加入流程。</summary>
        private void AcceptInvitation(ulong id)
        {
            modes.AcceptSteamInvite();
            lastLobby = id.ToString();
            OpenForm(false);
            Join();
        }

        /// <summary>取消连接并返回开始菜单。</summary>
        public void Back()
        {
            if (steamMode)
            {
                if (!creating) lastLobby = address.text;
                steam.Cancel();
            }
            else if (creating) localAddress = address.text;
            else remoteAddress = address.text;
            if (!steamMode && session.State == NetworkSessionState.Connecting) session.Stop();
            form.SetActive(false);
            menu.SetActive(true);
            if (menuError != null) menuError.text = "";
        }

        /// <summary>创建只允许自己的房间并进入场次选择。</summary>
        public void Solo()
        {
            if (steam.Busy) return;
            steamMode = false;
            inputError = null;
            SaveName(nickname.text);
            room.StartSolo(connection);
        }

        /// <summary>退出独立程序，编辑器内结束运行。</summary>
        public void Quit()
        {
#if UNITY_EDITOR
            UnityEditor.EditorApplication.isPlaying = false;
#else
            Application.Quit();
#endif
        }

        /// <summary>按本次会话类型复制房间号、单一直连地址，或展开全网卡房主的候选 IP 复制列表。</summary>
        private void CopyAddress()
        {
            if (!steamMode && directIpCopyMenu != null && directIpCopyMenu.TryHandleCopy())
                return;

            string directEndpoint = session.Role == NetworkSessionRole.Client && !string.IsNullOrEmpty(connectedEndpoint)
                ? connectedEndpoint
                : $"{address.text}:{port.text}";
            GUIUtility.systemCopyBuffer = steamMode ? steam.LobbyId.ToString() : directEndpoint;
        }

        /// <summary>提交时立即反馈，记录入口异常，允许用户修正后重新点击。</summary>
        private void SubmitSteam(bool host)
        {
            Debug.Log($"[Steam] Submit. host={host}, state={session.State}, busy={steam.Busy}");
            error.text = "正在检查 Steam 连接…";
            try
            {
                steam.Begin(host, host ? null : lastLobby);
            }
            catch (System.Exception ex)
            {
                Debug.LogException(ex);
                const string message = "Steam 请求异常，请重试并检查 Player.log。";
                steam.Cancel(message);
                error.text = message;
            }
        }

        /// <summary>按已确认的联机方式创建房间。</summary>
        private void Host()
        {
            if (steamMode) { SubmitSteam(true); return; }
            localAddress = address.text;
            if (TryReadPort(out int value))
                connection.StartHost(address.text, value);
        }

        /// <summary>加入输入地址对应的主机。</summary>
        private void Join()
        {
            if (steamMode)
            {
                lastLobby = address.text.Trim();
                SubmitSteam(false);
                return;
            }
            remoteAddress = address.text.Trim();
            if (!DirectIpCandidateResolver.TryParseEndpoint(
                remoteAddress,
                DirectIpCandidateResolver.DefaultPort,
                out string parsedAddress,
                out int parsedPort,
                out string parseError))
            {
                inputError = parseError;
                Refresh();
                return;
            }

            inputError = null;
            connectedEndpoint = $"{parsedAddress}:{parsedPort}";
            remoteAddress = connectedEndpoint;
            address.text = connectedEndpoint;
            connection.Connect(parsedAddress, parsedPort);
        }

        /// <summary>校验端口并优先显示当前输入错误。</summary>
        private bool TryReadPort(out int value)
        {
            bool valid = int.TryParse(port.text, out value) && value is >= 1 and <= ushort.MaxValue;
            inputError = valid ? null : "UDP 端口必须在 1 至 65535 之间。";
            if (!valid)
                Refresh();
            return valid;
        }

        /// <summary>显示连接状态，并根据会话阶段启用对应操作。</summary>
        private void Refresh()
        {
            bool offline = session.State == NetworkSessionState.Offline;
            bool idle = offline && !steam.Busy;
            modes.SetLocked(!idle);
            address.interactable = port.interactable = hostButton.interactable = joinButton.interactable = idle;
            disconnectButton.interactable = !offline && session.State != NetworkSessionState.Stopping;
            bool active = session.State == NetworkSessionState.Active;
            int listenPort = 0;
            if (active && !steamMode && session.Role == NetworkSessionRole.Host)
            {
                // 单人快捷开局使用回环地址，回到大厅后显示实际监听端点。
                var endpoint = connection.GetComponent<Unity.Netcode.Transports.UTP.UnityTransport>().ConnectionData;
                address.text = endpoint.ServerListenAddress;
                port.text = endpoint.Port.ToString();
                listenPort = endpoint.Port;
            }
            if (active)
            {
                form.SetActive(false);
                menu.SetActive(true);
            }
            bool steamActive = steamMode && active;
            bool multiIpHost = active && !steamMode && !room.Solo
                && session.Role == NetworkSessionRole.Host
                && DirectIpCandidateResolver.IsAnyListenAddress(address.text);
            copyButton.interactable = active && !room.Solo;
            if (!multiIpHost)
            {
                string directEndpoint = session.Role == NetworkSessionRole.Client && !string.IsNullOrEmpty(connectedEndpoint)
                    ? connectedEndpoint
                    : $"{address.text}:{port.text}";
                roomAddress.text = room.Solo ? "单人游戏" : steamMode ? steam.LobbyId.ToString() : directEndpoint;
            }
            // 菜单提示缺失时仍须完成会话状态刷新，避免中断建房和加入。
            string lastError = steamMode ? steam.Error : session.LastError;
            if (menuError != null) menuError.text = idle ? lastError ?? "" : "";
            if (steamMode)
            {
                error.text = steam.Status;
                steamForm.SetProgress(steam.Busy && !active, creating);
            }
            else if (offline) error.text = inputError ?? lastError ?? "";
            else if (session.State == NetworkSessionState.Connecting) error.text = "正在连接…";
            steamForm.Refresh(steamActive, room.InMatch);
            directIpCopyMenu?.Refresh(multiIpHost, listenPort, steamActive);
            string title = steamMode ? "Steam 房间" : "联机房间";
            status.text = active ? $"{title}   {room.Count}/4" : offline ? $"{title}   0/4" :
                session.State == NetworkSessionState.Stopping ? "正在退出" : "正在连接";
            for (int i = 0; i < memberSlots.Length; i++)
            {
                ulong id = active ? room.Member(i) : AuctionRoom.Empty;
                RefreshMemberSlot(i, memberSlots[i], id, active);
            }
        }

        /// <summary>配置单行自适应缩放，避免长昵称或状态文本换行撑挤相邻行。</summary>
        private static void ConfigureSingleLineFit(Text label, int minSize)
        {
            if (label == null) return;
            label.resizeTextMaxSize = label.fontSize;
            label.resizeTextMinSize = minSize;
            label.resizeTextForBestFit = true;
            label.horizontalOverflow = HorizontalWrapMode.Wrap;
            label.verticalOverflow = VerticalWrapMode.Truncate;
            label.lineSpacing = 1.3f;
        }

        /// <summary>按席位编号、玩家昵称与身份状态刷新单个成员槽位的两行显示。</summary>
        private void RefreshMemberSlot(int seatIndex, MemberSlotView slot, ulong id, bool active)
        {
            bool occupied = id != AuctionRoom.Empty;
            bool isHost = occupied && id == 0;
            bool isLocal = occupied && id == session.LocalClientId;

            if (slot.index != null)
            {
                slot.index.text = $"0{seatIndex + 1}";
                slot.index.color = !occupied ? EmptyIndexColor : isHost ? HostPrimaryColor : Color.white;
            }

            if (slot.name != null)
            {
                slot.name.text = occupied ? room.NameAt(seatIndex) : "空位";
                slot.name.color = !occupied ? EmptyNameColor : isHost ? HostPrimaryColor : Color.white;
            }

            if (slot.info != null)
            {
                bool isReady = occupied && !isHost && room.IsReadyAt(seatIndex);
                string readyText = isReady ? "已准备" : "未准备";
                // 第二行展示身份与准备状态，避免附加后缀挤压第一行昵称空间。
                slot.info.text = !occupied ? (active && room.Solo ? "单人模式" : "等待加入") :
                    isHost ? (isLocal ? "房主 · 我" : "房主") :
                    isLocal ? $"成员 · 我 · {readyText}" : $"成员 · {readyText}";
                slot.info.color = !occupied ? EmptyInfoColor :
                    isHost ? HostInfoColor :
                    isReady ? ReadyInfoColor :
                    isLocal ? LocalInfoColor : MemberInfoColor;
            }
        }
    }
}
