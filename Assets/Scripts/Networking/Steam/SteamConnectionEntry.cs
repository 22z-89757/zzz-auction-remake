using System;
using UnityEngine;
#if !UNITY_ANDROID && !DISABLESTEAMWORKS
using Steamworks;
#endif

namespace AuctionRemake.Networking
{
    /// <summary>协调大厅异步请求与同步 NGO 启动，不改变共享会话状态机。</summary>
    [DisallowMultipleComponent]
    public sealed class SteamConnectionEntry : MonoBehaviour
    {
        /// <summary>当前构建平台是否启用 Steam 联机（Android 或定义 DISABLESTEAMWORKS 时关闭）。</summary>
        public static bool PlatformSupported
        {
            get
            {
#if UNITY_ANDROID || DISABLESTEAMWORKS
                return false;
#else
                return true;
#endif
            }
        }
        /// <summary>记录本次 Steam 操作的进度，等待大厅时 NGO 仍为空闲。</summary>
        private enum Phase { Idle, Creating, Joining, Starting, Connected, Leaving }

        [SerializeField] private NetworkSession session;
        [SerializeField] private SteamNetworkTransport transport;
        [SerializeField] private AuctionRoom room;

        private readonly SteamRuntime runtime = new();
        private SteamLobbyService lobby;
        private Phase phase;
        private float deadline;
        private float nextCheck;
        private bool locked;
        private int attempt;
        private bool overlayChecked;
        public event Action Changed;
        public event Action<ulong> Invitation;
        public bool Busy => phase != Phase.Idle;
        public ulong LobbyId => lobby?.LobbyId ?? 0;
        public string Error { get; private set; }
        public string Status => phase switch
        {
            Phase.Creating => "正在创建 Steam 房间…",
            Phase.Joining => "正在加入 Steam 房间…",
            Phase.Starting => "正在建立 Steam 连接…",
            Phase.Leaving => "正在退出房间…",
            _ => Error == null ? "" : $"第 {attempt} 次尝试 · {Error}"
        };

        /// <summary>使用场景中指定的会话和房间绑定成员校验与状态监听。</summary>
        private void Awake()
        {
            transport.IsMember = id => !room.InMatch && lobby?.Contains(id) == true;
            session.Changed += SessionChanged;
            room.Changed += RoomChanged;
        }

        /// <summary>注册游戏运行期间的邀请，并处理从 Steam 邀请启动的命令行。</summary>
        private void Start()
        {
            if (!PlatformSupported) return;
            if (CheckSteam() != null) return;
            string[] args = Environment.GetCommandLineArgs();
            int index = Array.IndexOf(args, "+connect_lobby");
            if (index >= 0 && index + 1 < args.Length && ulong.TryParse(args[index + 1], out ulong id))
                ReceiveInvite(id);
        }

        /// <summary>允许用户在启动游戏后再登录 Steam。</summary>
        public string CheckSteam()
        {
            if (!PlatformSupported) return SteamRuntime.MobileUnavailableMessage;
            try
            {
                string error = runtime.EnsureOnline();
                if (error == null) lobby ??= new SteamLobbyService(ReceiveInvite);
                return error;
            }
            catch (Exception ex)
            {
                Debug.LogException(ex);
                return "Steam 大厅服务不可用，请重启 Steam 后重试。";
            }
        }

        /// <summary>邀请不得打断正在运行的 IP、单人或 Steam 会话。</summary>
        private void ReceiveInvite(ulong id)
        {
            if (!Busy && session.State == NetworkSessionState.Offline) Invitation?.Invoke(id);
        }

        /// <summary>发起建房或加入请求，等待 Steam 异步返回大厅资料。</summary>
        public void Begin(bool host, string number)
        {
            if (Busy || session.State != NetworkSessionState.Offline)
            {
                Debug.LogWarning($"[Steam] Request blocked. phase={phase}, session={session.State}");
                Changed?.Invoke();
                return;
            }
            ++attempt;
            Error = CheckSteam();
            ulong id = 0;
            if (Error == null && !host && !ulong.TryParse(number, out id)) Error = "请输入有效的 Steam 房间号。";
            if (Error != null)
            {
                Debug.LogWarning($"[Steam] Request {attempt}: {Error}");
                Changed?.Invoke();
                return;
            }
            phase = host ? Phase.Creating : Phase.Joining;
            Debug.Log($"[Steam] Request {attempt}: {phase}");
            deadline = Time.realtimeSinceStartup + 25;
            Changed?.Invoke();
            try
            {
                if (host) lobby.Create(runtime.UserId, LobbyReady);
                else lobby.Join(id, LobbyReady);
            }
            catch (Exception exception)
            {
                Debug.LogWarning($"Steam 请求失败：{exception.Message}");
                Cancel("Steam 请求失败，请检查登录状态后重试。");
            }
        }

        /// <summary>大厅就绪后才同步调用适配器，启动返回成功仍需等待本地连接完成。</summary>
        private void LobbyReady(string error)
        {
            Debug.Log($"[Steam] Lobby callback. phase={phase}, result={error ?? "OK"}");
            if (error != null || session.State != NetworkSessionState.Offline)
            {
                Finish(error ?? "已有其他会话。");
                return;
            }
            bool host = phase == Phase.Creating;
            phase = Phase.Starting;
            deadline = Time.realtimeSinceStartup + 30;
            Changed?.Invoke();
            var adapter = new SteamConnectionAdapter(transport, lobby.HostId);
            bool started = host ? session.StartHost(adapter) : session.Connect(adapter);
            if (!started && Busy) Cancel(session.LastError ?? "Steam 连接启动失败。");
        }

        /// <summary>同步会话生命周期，只有房主进入 Active 后才允许加入。</summary>
        private void SessionChanged()
        {
            if (phase is Phase.Idle or Phase.Creating or Phase.Joining) return;
            switch (session.State)
            {
                case NetworkSessionState.Active when phase == Phase.Starting:
                    if (session.Role == NetworkSessionRole.Host && !lobby.Publish())
                    {
                        Cancel("无法开放 Steam 房间。");
                        return;
                    }
                    phase = Phase.Connected;
                    Debug.Log($"[Steam] NGO connected. role={session.Role}, overlay={IsOverlayEnabled()}");
                    locked = false;
                    Changed?.Invoke();
                    break;
                case NetworkSessionState.Stopping:
                    phase = Phase.Leaving;
                    lobby.Leave();
                    Changed?.Invoke();
                    break;
                case NetworkSessionState.Offline:
                    Finish(Error ?? session.LastError);
                    break;
            }
        }

        /// <summary>对局期间禁入，回到大厅恢复正常准入。</summary>
        private void RoomChanged()
        {
            if (phase != Phase.Connected || session.Role != NetworkSessionRole.Host || locked == room.InMatch) return;
            if (lobby.SetJoinable(!room.InMatch)) locked = room.InMatch;
        }

        /// <summary>处理主线程回调、超时、离线和房主迁移。</summary>
        private void Update()
        {
            if (!PlatformSupported) return;
            runtime.Tick();
            if (!overlayChecked && lobby != null && Time.realtimeSinceStartup >= 8f)
            {
                overlayChecked = true;
                Debug.Log($"[Steam] Overlay after startup={IsOverlayEnabled()}");
            }
            if (phase is Phase.Idle or Phase.Leaving) return;
            float now = Time.realtimeSinceStartup;
            if (phase != Phase.Connected && now > deadline) { Cancel("Steam 连接超时，请重试。"); return; }
            if (now < nextCheck) return;
            nextCheck = now + 1;
            if (!runtime.Online) Cancel("Steam 已离线。");
            else if (LobbyId != 0 && (!lobby.OwnerPresent || !lobby.Contains(runtime.UserId))) Cancel("房主已离开或房间已关闭。");
            else RoomChanged();
        }

        /// <summary>打开 Steam 浮层，浮层不可用时提示复制房间号。</summary>
        public bool Invite()
        {
            if (!PlatformSupported || phase != Phase.Connected || room.InMatch) return false;
            bool overlayReady = IsOverlayEnabled();
            Debug.Log($"[Steam] Invite. overlay={overlayReady}");
            if (!overlayReady) return false;
            lobby.Invite();
            return true;
        }

        /// <summary>查询当前平台上的 Steam 游戏内浮层是否已就绪。</summary>
        private static bool IsOverlayEnabled()
        {
#if !UNITY_ANDROID && !DISABLESTEAMWORKS
            return SteamUtils.IsOverlayEnabled();
#else
            return false;
#endif
        }

        /// <summary>取消大厅请求或关闭本入口启动的 NGO 会话。</summary>
        public void Cancel(string reason = null)
        {
            if (!Busy || phase == Phase.Leaving) return;
            Error = reason;
            if (phase is Phase.Creating or Phase.Joining || session.State == NetworkSessionState.Offline)
                Finish(reason);
            else session.Stop();
        }

        /// <summary>清除大厅和连接状态，保留失败原因供面板显示。</summary>
        private void Finish(string error)
        {
            // NGO 启动中途抛错时可能从未进入监听，仍需释放已注册的回调。
            if (session.State == NetworkSessionState.Offline) transport.Shutdown();
            lobby.Leave();
            Debug.Log($"[Steam] Finished. phase={phase}, error={error ?? "none"}");
            Error = error;
            phase = Phase.Idle;
            Changed?.Invoke();
        }

        /// <summary>先释放网络与大厅，再关闭 Steam SDK。</summary>
        private void OnDestroy()
        {
            if (session != null) session.Changed -= SessionChanged;
            if (room != null) room.Changed -= RoomChanged;
            transport?.Shutdown();
            lobby?.Dispose();
            runtime.Dispose();
        }
    }
}
