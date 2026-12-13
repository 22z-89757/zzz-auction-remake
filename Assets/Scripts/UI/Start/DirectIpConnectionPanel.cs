using AuctionRemake.Data;
using UnityEngine;
using UnityEngine.UI;

namespace AuctionRemake.Networking
{
    /// <summary>处理开始页的房间连接与选场次页的成员显示。</summary>
    [DisallowMultipleComponent]
    public sealed class DirectIpConnectionPanel : MonoBehaviour
    {
        private DirectIpConnectionEntry connection;
        private AuctionRoom room;
        [SerializeField] private Text[] members;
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
        private bool creating;
        private NetworkSession session;
        private string inputError;

        /// <summary>由主场景装配根在面板首次启用前注入直连入口与房间。</summary>
        internal void Initialize(DirectIpConnectionEntry entry, AuctionRoom auctionRoom, PlayerSaveService saveService)
        {
            saves = saveService;
            nickname.characterLimit = PlayerSaveData.NicknameLimit;
            nickname.SetTextWithoutNotify(saves.Data.nickname);
            connection = entry;
            session = entry.Session;
            room = auctionRoom;
        }

        /// <summary>订阅会话变化和面板操作，并显示当前状态。</summary>
        private void OnEnable()
        {
            nickname.onEndEdit.AddListener(SaveName);
            foreach (var member in members)
            {
                member.resizeTextMaxSize = member.fontSize;
                member.resizeTextMinSize = 11;
                member.resizeTextForBestFit = true;
            }
            address.characterLimit = 21;
            if (session.State == NetworkSessionState.Offline && address.text == "127.0.0.1")
            {
                try
                {
                    foreach (var ip in System.Net.Dns.GetHostAddresses(System.Net.Dns.GetHostName()))
                    {
                        if (ip.AddressFamily != System.Net.Sockets.AddressFamily.InterNetwork || System.Net.IPAddress.IsLoopback(ip)) continue;
                        address.text = ip.ToString();
                        break;
                    }
                }
                catch (System.Net.Sockets.SocketException) { /* 无网卡时仍可本机测试。 */ }
            }
            localAddress = address.text;
            session.Changed += Refresh;
            room.Changed += Refresh;
            copyButton.onClick.AddListener(CopyAddress);
            hostButton.onClick.AddListener(Host);
            joinButton.onClick.AddListener(Join);
            disconnectButton.onClick.AddListener(session.Stop);
            Refresh();
        }

        /// <summary>移除监听，使面板可以安全地停用和重新显示。</summary>
        private void OnDisable()
        {
            nickname.onEndEdit.RemoveListener(SaveName);
            session.Changed -= Refresh;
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
            SaveName(nickname.text);
            creating = host;
            heading.text = host ? "创建房间" : "加入房间";
            hint.text = host ? "选择本机局域网 IP，建房后可复制地址。" : "输入房主 IP，也可直接粘贴 IP:端口。";
            address.text = host ? localAddress : remoteAddress;
            hostButton.gameObject.SetActive(host);
            joinButton.gameObject.SetActive(!host);
            menu.SetActive(false);
            form.SetActive(true);
            error.text = "";
        }

        /// <summary>取消连接并返回开始菜单。</summary>
        public void Back()
        {
            if (creating) localAddress = address.text;
            else remoteAddress = address.text;
            if (session.State == NetworkSessionState.Connecting) session.Stop();
            form.SetActive(false);
            menu.SetActive(true);
            if (menuError != null) menuError.text = "";
        }

        /// <summary>创建只允许自己的房间并进入场次选择。</summary>
        public void Solo()
        {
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

        /// <summary>复制房间地址及端口。</summary>
        private void CopyAddress()
        {
            GUIUtility.systemCopyBuffer = $"{address.text}:{port.text}";
        }

        /// <summary>使用指定的本机 IPv4 地址监听。</summary>
        private void Host()
        {
            localAddress = address.text;
            if (TryReadPort(out int value))
                connection.StartHost(address.text, value);
        }

        /// <summary>加入输入地址对应的主机。</summary>
        private void Join()
        {
            string[] endpoint = address.text.Trim().Split(':');
            if (endpoint.Length == 2 && ushort.TryParse(endpoint[1], out ushort pastedPort))
            {
                address.text = endpoint[0];
                port.text = pastedPort.ToString();
            }
            remoteAddress = address.text;
            if (TryReadPort(out int value))
                connection.Connect(address.text, value);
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
            address.interactable = port.interactable = hostButton.interactable = joinButton.interactable = offline;
            disconnectButton.interactable = !offline && session.State != NetworkSessionState.Stopping;
            bool active = session.State == NetworkSessionState.Active;
            if (active && session.Role == NetworkSessionRole.Host)
            {
                // 单人快捷开局使用回环地址，回到大厅后显示实际监听端点。
                var endpoint = connection.GetComponent<Unity.Netcode.Transports.UTP.UnityTransport>().ConnectionData;
                address.text = endpoint.ServerListenAddress;
                port.text = endpoint.Port.ToString();
            }
            if (active)
            {
                form.SetActive(false);
                menu.SetActive(true);
            }
            copyButton.interactable = active && !room.Solo;
            roomAddress.text = room.Solo ? "单人游戏" : $"{address.text}:{port.text}";
            // 菜单提示缺失时仍须完成会话状态刷新，避免中断建房和加入。
            if (menuError != null) menuError.text = offline ? session.LastError ?? "" : "";
            if (session.State == NetworkSessionState.Connecting) error.text = "正在连接…";
            status.text = active ? $"联机房间   {room.Count}/4" : offline ? "联机房间   0/4" :
                session.State == NetworkSessionState.Stopping ? "正在退出" : "正在连接";
            for (int i = 0; i < members.Length; i++)
            {
                ulong id = active ? room.Member(i) : AuctionRoom.Empty;
                string label = id == AuctionRoom.Empty ? "等待加入" : room.NameAt(i) + (id == 0 ? "（房主）" : "");
                if (id != AuctionRoom.Empty && id == session.LocalClientId)
                    label = id == 0 ? room.NameAt(i) + "（房主·我）" : label + "（我）";
                members[i].text = $"  0{i + 1}     {label}";
                members[i].color = id == AuctionRoom.Empty ? new Color(0.61f, 0.63f, 0.65f) :
                    id == 0 ? new Color(1f, 0.86f, 0.19f) : Color.white;
            }
            if (offline) error.text = inputError ?? session.LastError ?? string.Empty;
        }
    }
}
