using UnityEngine;
using UnityEngine.UI;

namespace AuctionRemake.Networking
{
    /// <summary>在主场景提供临时的直连测试操作和状态显示。</summary>
    [DisallowMultipleComponent]
    public sealed class DirectIpConnectionPanel : MonoBehaviour
    {
        [SerializeField] private DirectIpConnectionEntry connection;
        [SerializeField] private GameObject details;
        [SerializeField] private Button toggleButton;
        [SerializeField] private InputField address;
        [SerializeField] private InputField port;
        [SerializeField] private Button hostButton;
        [SerializeField] private Button joinButton;
        [SerializeField] private Button disconnectButton;
        [SerializeField] private Text status;
        [SerializeField] private Text error;

        private NetworkSession session;
        private string inputError;

        /// <summary>订阅会话变化和面板操作，并显示当前状态。</summary>
        private void OnEnable()
        {
            session = connection.Session;
            session.Changed += Refresh;
            toggleButton.onClick.AddListener(Toggle);
            hostButton.onClick.AddListener(Host);
            joinButton.onClick.AddListener(Join);
            disconnectButton.onClick.AddListener(session.Stop);
            Refresh();
        }

        /// <summary>移除监听，使面板可以安全地停用和重新显示。</summary>
        private void OnDisable()
        {
            session.Changed -= Refresh;
            toggleButton.onClick.RemoveListener(Toggle);
            hostButton.onClick.RemoveListener(Host);
            joinButton.onClick.RemoveListener(Join);
            disconnectButton.onClick.RemoveListener(session.Stop);
        }

        /// <summary>展开或收起直连操作区。</summary>
        private void Toggle()
        {
            details.SetActive(!details.activeSelf);
        }

        /// <summary>用输入的监听地址创建主机。</summary>
        private void Host()
        {
            if (TryReadPort(out int value))
                connection.StartHost(address.text, value);
        }

        /// <summary>加入输入地址对应的主机。</summary>
        private void Join()
        {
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
            status.text = $"{session.State}  |  {session.Role}  |  ID {session.LocalClientId?.ToString() ?? "—"}";
            error.text = inputError ?? session.LastError ?? string.Empty;
        }
    }
}
