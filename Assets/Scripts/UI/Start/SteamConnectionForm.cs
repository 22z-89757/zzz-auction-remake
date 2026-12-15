using AuctionRemake.Networking;
using UnityEngine;
using UnityEngine.UI;

namespace AuctionRemake.UI.Start
{
    /// <summary>复用开始界面的地址输入框与大厅操作栏，按模式切换可见字段。</summary>
    internal sealed class SteamConnectionForm
    {
        private readonly InputField address;
        private readonly InputField port;
        private readonly Text addressLabel;
        private readonly Text portLabel;
        private readonly Text tag;
        private readonly Text note;
        private readonly Text tip;
        private readonly Text hostLabel;
        private readonly Text joinLabel;
        private readonly Button copy;
        private readonly Button leave;
        private readonly Button invite;
        private readonly Text roomAddress;
        private readonly SteamConnectionEntry entry;
        private bool compact;

        /// <summary>从原有表单定位标签，用复制按钮的样式生成邀请按钮。</summary>
        internal SteamConnectionForm(InputField address, InputField port, Button copy, Button leave,
            Text roomAddress, SteamConnectionEntry entry)
        {
            this.address = address;
            this.port = port;
            this.copy = copy;
            this.leave = leave;
            this.roomAddress = roomAddress;
            this.entry = entry;
            var body = address.transform.parent;
            hostLabel = body.Find("Host/Surface/Label").GetComponent<Text>();
            joinLabel = body.Find("Join/Surface/Label").GetComponent<Text>();
            addressLabel = body.Find("AddressLabel").GetComponent<Text>();
            portLabel = body.Find("PortLabel").GetComponent<Text>();
            tag = body.Find("HeaderBar/LanTag/Label").GetComponent<Text>();
            note = body.Find("HeaderBar/CrossLanNote").GetComponent<Text>();
            tip = body.Find("FooterBar/Tip").GetComponent<Text>();
            invite = Object.Instantiate(copy, copy.transform.parent);
            invite.name = "InviteSteamFriends";
            Layout(invite, 75, 58, "邀请");
            invite.onClick.AddListener(Invite);
            invite.gameObject.SetActive(false);
            roomAddress.resizeTextForBestFit = true;
            roomAddress.resizeTextMinSize = 11;
            roomAddress.resizeTextMaxSize = 15;
        }

        /// <summary>同步按钮文案与请求进度，避免禁用状态看起来像点击无效。</summary>
        internal void SetProgress(bool busy, bool host)
        {
            hostLabel.text = busy && host ? "正在创建…" : "创建房间";
            joinLabel.text = busy && !host ? "正在加入…" : "加入房间";
        }

        /// <summary>按联机方式与房主/成员身份切换可见字段：Steam 建房隐藏地址，直连加入合并为单格 IP:端口。</summary>
        internal void Show(bool steam, bool host)
        {
            SetProgress(false, host);
            bool showPort = !steam && host;
            bool fullWidthAddress = steam || !host;
            tag.text = steam ? "STEAM" : "DIRECT LAN";
            note.text = steam ? "· Steam 好友联机" : "· 局域网 IP 直连";
            tip.text = steam
                ? "按 ESC 取消并返回开始界面"
                : host
                    ? "默认 0.0.0.0 监听全部网卡 · 按 ESC 返回开始界面"
                    : "直接粘贴房主复制的「IP:端口」（省略端口默认 7777）· 按 ESC 返回开始界面";
            addressLabel.text = steam ? "Steam 房间号" : host ? "房间 IP 地址" : "房间地址（IP:端口）";
            portLabel.gameObject.SetActive(showPort);
            port.gameObject.SetActive(showPort);
            addressLabel.gameObject.SetActive(!steam || !host);
            address.gameObject.SetActive(!steam || !host);
            ((RectTransform)address.transform).SetSizeWithCurrentAnchors(RectTransform.Axis.Horizontal, fullWidthAddress ? 610 : 412);
        }

        /// <summary>在原有两按钮区域内切换为三按钮布局，单人和 IP 模式恢复原样。</summary>
        internal void Refresh(bool steam, bool inMatch)
        {
            invite.interactable = steam && !inMatch;
            if (compact == steam) return;
            compact = steam;
            invite.gameObject.SetActive(steam);
            Layout(copy, 12, steam ? 58 : 89, steam ? "复制" : "复制地址");
            Layout(leave, steam ? 138 : 107, steam ? 58 : 89, steam ? "退出" : "退出房间");
        }

        /// <summary>同步调整固定宽度按钮和文字，避免标签互相遮挡。</summary>
        private static void Layout(Button button, float x, float width, string label)
        {
            var rect = (RectTransform)button.transform;
            rect.anchoredPosition = new Vector2(x, rect.anchoredPosition.y);
            rect.SetSizeWithCurrentAnchors(RectTransform.Axis.Horizontal, width);
            var text = button.GetComponentInChildren<Text>(true);
            text.rectTransform.SetSizeWithCurrentAnchors(RectTransform.Axis.Horizontal, width);
            text.text = label;
        }

        /// <summary>浮层不可用时直接复制房间号，让玩家仍可分享。</summary>
        private void Invite()
        {
            if (entry.Invite()) return;
            GUIUtility.systemCopyBuffer = entry.LobbyId.ToString();
            roomAddress.text = $"浮层不可用，已复制\n{entry.LobbyId}";
        }
    }
}
