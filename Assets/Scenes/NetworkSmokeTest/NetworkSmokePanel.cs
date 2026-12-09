using System;
using UnityEngine;
using UnityEngine.UI;

namespace AuctionRemake.Networking.SmokeTest
{
    /// <summary>提供测试场景的连接操作、状态显示和独立服务器入口。</summary>
    public sealed class NetworkSmokePanel : MonoBehaviour
    {
        [SerializeField] private DirectIpConnectionEntry connectionEntry;
        [SerializeField] private NetworkCounter counter;
        [SerializeField] private GameObject interfaceRoot;
        [SerializeField] private InputField address;
        [SerializeField] private InputField port;
        [SerializeField] private Text status;
        [SerializeField] private Text details;
        [SerializeField] private Text error;
        [SerializeField] private Button hostButton;
        [SerializeField] private Button joinButton;
        [SerializeField] private Button stopButton;
        [SerializeField] private Button incrementButton;

        private const string DefaultAddress = "127.0.0.1";
        private const int DefaultPort = 7777;
        private string inputError;
        private bool headless;
        private NetworkSession session;

        /// <summary>绑定测试界面，或按命令行参数启动独立服务器。</summary>
        private void Start()
        {
            session = connectionEntry != null ? connectionEntry.Session : null;
            if (session == null)
            {
                Debug.LogError("[NetworkSmoke] 请绑定直连入口及其会话组件。", this);
                enabled = false;
                return;
            }

            session.Changed += LogSession;
            session.ClientJoined += LogJoin;
            session.ClientLeft += LogLeave;

            string[] args = Environment.GetCommandLineArgs();
            headless = Array.IndexOf(args, "--network-server") >= 0;
            if (headless)
            {
                interfaceRoot.SetActive(false);
                string listenAddress = ReadArgument(args, "--network-listen-address", DefaultAddress);
                string portValue = ReadArgument(args, "--network-port", DefaultPort.ToString());
                if (!int.TryParse(portValue, out int listenPort) || !connectionEntry.StartServer(listenAddress, listenPort))
                {
                    Debug.LogError($"[NetworkSmoke] Server start failed: {session.LastError ?? "Invalid UDP port."}");
                    Application.Quit(1);
                }
                else
                {
                    Debug.Log($"[NetworkSmoke] Listening on {listenAddress}:{listenPort}");
                }

                return;
            }

            address.SetTextWithoutNotify(DefaultAddress);
            port.SetTextWithoutNotify(DefaultPort.ToString());
            hostButton.onClick.AddListener(Host);
            joinButton.onClick.AddListener(Join);
            stopButton.onClick.AddListener(session.Stop);
            incrementButton.onClick.AddListener(counter.RequestIncrement);
        }

        /// <summary>读取命令行选项，缺失的选项使用默认值。</summary>
        private static string ReadArgument(string[] args, string name, string fallback)
        {
            int index = Array.IndexOf(args, name);
            if (index < 0)
            {
                return fallback;
            }

            return index + 1 < args.Length ? args[index + 1] : string.Empty;
        }

        /// <summary>使用界面输入的地址与端口开房。</summary>
        private void Host()
        {
            if (ReadPort(out int value))
            {
                connectionEntry.StartHost(address.text, value);
            }
        }

        /// <summary>连接界面输入的服务器。</summary>
        private void Join()
        {
            if (ReadPort(out int value))
            {
                connectionEntry.Connect(address.text, value);
            }
        }

        /// <summary>解析端口文本，并记录输入错误。</summary>
        private bool ReadPort(out int value)
        {
            bool parsed = int.TryParse(port.text, out value);
            inputError = parsed ? null : "UDP port must be a number between 1 and 65535.";
            return parsed;
        }

        /// <summary>显示当前角色、服务器时间和同步计数。</summary>
        private void Update()
        {
            if (headless)
            {
                return;
            }

            var clientId = session.LocalClientId;
            status.text = $"{session.State}  |  {session.Role}";
            details.text = $"Client ID  {clientId?.ToString() ?? "—"}\n"
                + $"Server time  {session.ServerTime?.ToString("F1") ?? "—"} s\n"
                + $"Shared count  {counter.Count?.ToString() ?? "—"}";
            error.text = inputError ?? session.LastError;

            bool offline = session.State == NetworkSessionState.Offline;
            hostButton.interactable = joinButton.interactable = address.interactable = port.interactable = offline;
            stopButton.interactable = !offline && session.State != NetworkSessionState.Stopping;
            incrementButton.interactable = clientId.HasValue && counter.IsSpawned;
        }

        /// <summary>把会话状态和最后一次错误写入 Player 日志。</summary>
        private void LogSession()
        {
            Debug.Log($"[NetworkSmoke] {session.Role} {session.State} local={session.LocalClientId?.ToString() ?? "none"} error={session.LastError ?? "none"}");
        }

        /// <summary>记录服务器收到的客户端加入事件。</summary>
        private void LogJoin(ulong clientId)
        {
            Debug.Log($"[NetworkSmoke] Joined {clientId}");
        }

        /// <summary>记录服务器收到的客户端离开事件。</summary>
        private void LogLeave(ulong clientId)
        {
            Debug.Log($"[NetworkSmoke] Left {clientId}");
        }

        /// <summary>移除界面使用的会话事件订阅。</summary>
        private void OnDestroy()
        {
            if (session != null)
            {
                session.Changed -= LogSession;
                session.ClientJoined -= LogJoin;
                session.ClientLeft -= LogLeave;
            }
        }
    }
}
