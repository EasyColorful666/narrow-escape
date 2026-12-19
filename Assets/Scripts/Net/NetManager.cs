using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Cysj.Online;
using NarrowEscape.AI;
using NarrowEscape.Core;
using NarrowEscape.UI;
using NarrowEscape.World;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace NarrowEscape.Net
{
    /// <summary>
    /// 联机合作（Builda Online · 长运行房间 coop-survival）。
    ///
    /// 协议（与 server/room/room.ts 一一对应）：
    ///   客户端 → Room   op1 HELLO(可靠)  op2 STATE(不可靠, 10Hz)  op3 EVENT(可靠)
    ///   Room → 客户端   op10 WELCOME  op11 ROSTER  op12 汇总状态(4Hz)  op13 玩法事件
    ///
    /// 信任模型：客户端权威自报位置/姿态/血量（Room 夹取范围与频率），建造/拆除/僵尸受击与倒下/喊叫
    /// 走可靠事件，Room 分配建造编号并广播。只用于 2~4 人合作展示，不做反作弊保证。
    ///
    /// 本地测试（编辑器 / -online-local）：ws://127.0.0.1:7350/ws，合成身份 local:&lt;player-id&gt;
    /// （用 -netid player-b 可切身份）。真机/WebGL：凭证从 Builda.requestToken 取，gameId 从运行时读。
    /// </summary>
    public sealed class NetManager : MonoBehaviour
    {
        public enum NetState { Idle, Connecting, Connected, Reconnecting, Left, Failed }

        public const string MatchKey = "coop-survival";
        const string LocalGateway = "ws://127.0.0.1:7350/ws";
        const string LocalGameId = "local-game";
        const string OnlineGateway = "wss://builda-online.poni.fun/ws";

        // 客户端 -> Room
        const int OpHello = 1;
        const int OpState = 2;
        const int OpEvent = 3;
        // Room -> 客户端
        const int OutWelcome = 10;
        const int OutRoster = 11;
        const int OutState = 12;
        const int OutEvent = 13;

        const float StateHz = 0.1f;       // 10Hz 自报状态（Room 限 15/s，汇总 4Hz）
        const int MaxRemotePlayers = 16;

        public static NetManager Instance { get; private set; }
        /// <summary>主菜单点「联机合作」时置真，Bootstrap 建完世界后消费。</summary>
        public static bool PendingStart;

        public NetState State { get; private set; } = NetState.Idle;
        public string StatusText { get; private set; } = "";
        public string ErrorText { get; private set; } = "";
        public string RoomId { get; private set; } = "";
        public string LocalUid { get; private set; } = "";
        public string LocalName { get; private set; } = "";
        public int MaxPlayers { get; private set; } = 4;
        public bool Connected => State == NetState.Connected && _room != null;
        public readonly List<PlayerInfo> Players = new List<PlayerInfo>();
        public readonly List<string> Log = new List<string>();
        public UI.NetPanel Panel { get; private set; }

        /// <summary>当前房间里的远端队友替身（倒地救援判定用，只在主线程遍历）。</summary>
        public IEnumerable<RemotePlayer> Remotes
        {
            get
            {
                foreach (var kv in _remotes)
                    if (kv.Value != null) yield return kv.Value;
            }
        }

        public sealed class PlayerInfo { public string Uid; public string Name; public bool Online; }

        // 场景引用
        PlayerCombat _combat;
        PlayerMotor _motor;
        PlayerHealth _health;
        PlayerVoice _voice;
        BuildSystem _build;
        Transform _host;
        Camera _cam;
        Canvas _tagCanvas;

        // SDK 对象（仅存内存）
        OnlineClient _client;
        OnlineSocket _socket;
        OnlineRoom _room;
        CancellationTokenSource _cts;
        bool _started;
        bool _leaving;

        readonly ConcurrentQueue<Action> _mainQueue = new ConcurrentQueue<Action>();
        readonly ConcurrentQueue<RoomMessage> _inbox = new ConcurrentQueue<RoomMessage>();

        readonly Dictionary<string, RemotePlayer> _remotes = new Dictionary<string, RemotePlayer>();
        readonly Dictionary<string, string> _names = new Dictionary<string, string>();
        readonly Dictionary<string, bool> _online = new Dictionary<string, bool>();
        readonly List<PlayerInfo> _rosterBuf = new List<PlayerInfo>();

        int _stateSeq;
        int _evtSeq;
        float _stateTimer;
        int _pendingDirty;

        // 建造回执对账
        int _nextLocalNid = 1;
        readonly Dictionary<int, BuildPiece> _pendingBuilds = new Dictionary<int, BuildPiece>();
        readonly HashSet<int> _dismantledBeforeAck = new HashSet<int>();

        // 僵尸受击节流
        readonly Dictionary<int, float> _zHitCd = new Dictionary<int, float>();
        static bool _applyingRemote;

        // =========================================================== 绑定
        public void Bind(GameObject player, Transform host, Camera cam, UI.NetPanel panel)
        {
            Instance = this;
            _host = host;
            _cam = cam;
            Panel = panel;
            if (player != null)
            {
                _combat = player.GetComponent<PlayerCombat>();
                _motor = player.GetComponent<PlayerMotor>();
                _health = player.GetComponent<PlayerHealth>();
                _voice = player.GetComponent<PlayerVoice>();
                _build = player.GetComponent<BuildSystem>();
            }
            if (_voice != null) _voice.Shouted += OnLocalShout;
            if (_build != null)
            {
                _build.Placed += OnLocalBuildPlaced;
                _build.Dismantled += OnLocalBuildDismantled;
            }
            Zombie.AnyHurt += OnZombieHurt;
            Zombie.AnyDied += OnZombieDied;

            if (_tagCanvas == null)
            {
                _tagCanvas = UiKit.Canvas("UI_NetTags", 108);
                _tagCanvas.transform.SetParent(transform, false);
                var raycaster = _tagCanvas.GetComponent<UnityEngine.UI.GraphicRaycaster>();
                if (raycaster != null) Destroy(raycaster);
            }
            if (panel != null) panel.Bind(this);
        }

        void OnDestroy()
        {
            if (_voice != null) _voice.Shouted -= OnLocalShout;
            if (_build != null)
            {
                _build.Placed -= OnLocalBuildPlaced;
                _build.Dismantled -= OnLocalBuildDismantled;
            }
            Zombie.AnyHurt -= OnZombieHurt;
            Zombie.AnyDied -= OnZombieDied;
            if (State == NetState.Connected || State == NetState.Reconnecting || State == NetState.Connecting)
                _ = LeaveAsync(closeOnly: true);
            if (Instance == this) Instance = null;
        }

        // =========================================================== 连接流程
        public void StartOnline()
        {
            if (_started) return;
            _started = true;
            _ = ConnectFlow();
        }

        static string ArgValue(string key)
        {
            var args = Environment.GetCommandLineArgs();
            for (int i = 0; i < args.Length - 1; i++)
                if (args[i] == key) return args[i + 1];
            return null;
        }

        static bool UseLocalMock()
        {
#if UNITY_EDITOR
            return true;
#else
            return ArgValue("-online-local") != null;
#endif
        }

        static string MakeName(string uid)
        {
            if (string.IsNullOrEmpty(uid)) return "幸存者";
            // local:player-a / roleId 只取末尾一小段做短名，重名再退完整 id
            string core = uid.StartsWith("local:", StringComparison.Ordinal) ? uid.Substring(6) : uid;
            if (core.Length <= 3) return "幸存者" + core.ToUpperInvariant();
            return "幸存者" + core.Substring(core.Length - 3).ToUpperInvariant();
        }

        static string ShortName(string uid) => MakeName(uid);

        static Task<string> RequestBuildaToken()
        {
            var tcs = new TaskCompletionSource<string>();
            Builda.BuildaSDK.RequestToken(r =>
            {
                if (r != null && r.Ok && r.DataMap != null &&
                    r.DataMap.TryGetValue("token", out var v) && v is string s && s.Length > 0)
                {
                    tcs.TrySetResult(s);
                }
                else
                {
                    string code = r != null && r.Error != null ? r.Error.Code : "NO_DATA";
                    tcs.TrySetException(new Exception("requestToken 失败: " + code));
                }
            });
            return tcs.Task;
        }

        async Task ConnectFlow()
        {
            State = NetState.Connecting;
            ErrorText = "";
            SetStatus("正在获取联机凭证…");
            _cts = new CancellationTokenSource();
            string localId = ArgValue("-netid") ?? "player-a";
            try
            {
                string gateway, gameId, token;
                if (UseLocalMock())
                {
                    gateway = LocalGateway;
                    gameId = LocalGameId;
                    token = "local:" + localId;
                    LocalUid = localId;
                }
                else
                {
                    gateway = OnlineGateway;
                    gameId = Builda.BuildaSDK.RuntimeGameId();
                    if (string.IsNullOrEmpty(gameId))
                        throw new Exception("尚未绑定 Builda gameId，无法进入线上房间");
                    token = await RequestBuildaToken();
                }
                if (_leaving) return;

                SetStatus("正在连接联机服务器…");
                _client = new OnlineClient(new OnlineClientConfig
                {
                    GatewayUrl = gateway,
                    GameId = gameId,
                    DefaultQueueName = MatchKey,
                    GatewayConnectTimeout = TimeSpan.FromSeconds(12),
                    RequestTimeout = TimeSpan.FromSeconds(15),
                });
                _socket = _client.CreateSocket();
                BindSocketEvents(_socket);
                var session = _client.RestoreSession(token);
                await _socket.ConnectAsync(session, _cts.Token);
                if (_leaving) return;
                string uid = session.UserId;
                LocalUid = !string.IsNullOrEmpty(uid) ? uid : LocalUid;
                LocalName = MakeName(LocalUid);
                Debug.Log("[net] authenticated uid=" + LocalUid);

                SetStatus("正在进入房间…");
                string key = Guid.NewGuid().ToString("N");
                var ticket = await _socket.JoinRoomAsync(MatchKey, new MatchJoinOptions
                {
                    AllowCreate = true,
                    IdempotencyKey = key,
                }, _cts.Token);
                if (_leaving) return;
                SetStatus("正在等待房间确认…");
                try
                {
                    _room = await _socket.WaitAndConnectMatchedRoomAsync(ticket, null, key + "-connect", _cts.Token);
                }
                catch (OnlineException ex) when (ex.Code == "MATCH_TICKET_TERMINAL")
                {
                    try { await _socket.SettleMatchTicketAsync(ticket, key + "-settle", CancellationToken.None); } catch { }
                    throw new Exception("房间准入已结束");
                }
                if (_leaving) return;
                RoomId = _room.RoomId;
                State = NetState.Connected;
                SetStatus("已连接 · " + RoomId);
                AddLog("已加入房间 " + RoomId);
                SendHello();
                _mainQueue.Enqueue(() => UI.Hud.Toast("联机已连接 · 房间 " + RoomId + " · F7 查看队友"));
                Debug.Log("[net] room connected " + RoomId + " as " + LocalUid);
            }
            catch (OperationCanceledException)
            {
                if (!_leaving) { State = NetState.Failed; ErrorText = "已取消"; SetStatus("连接已取消"); }
            }
            catch (Exception ex)
            {
                if (_leaving) return;
                State = NetState.Failed;
                var oe = ex as OnlineException;
                ErrorText = (oe != null ? "[" + oe.Code + "] " : "") + ex.Message;
                SetStatus("连接失败：" + ErrorText);
                Debug.LogWarning("[net] connect failed: " + ex);
                _mainQueue.Enqueue(() => UI.Hud.Toast("联机失败：" + ErrorText));
            }
        }

        void BindSocketEvents(OnlineSocket socket)
        {
            socket.Connected += () => Enqueue(() =>
            {
                if (State == NetState.Reconnecting)
                {
                    State = NetState.Connected;
                    SetStatus("已重连 · " + RoomId);
                    AddLog("已重新连接");
                }
            });
            socket.Closed += (code, reason) => Enqueue(() =>
            {
                if (_leaving || State == NetState.Left) return;
                State = NetState.Failed;
                ErrorText = "连接已断开(" + code + ")" + (string.IsNullOrEmpty(reason) ? "" : " " + reason);
                SetStatus(ErrorText);
                AddLog(ErrorText);
            });
            socket.GatewayReconnecting += _ => Enqueue(() =>
            {
                if (_leaving || State == NetState.Left) return;
                State = NetState.Reconnecting;
                SetStatus("网络波动，正在重连…");
            });
            socket.GatewayReconnected += () => Enqueue(() =>
            {
                if (_leaving || State == NetState.Left) return;
                if (State == NetState.Reconnecting)
                {
                    State = NetState.Connected;
                    SetStatus("已重连 · " + RoomId);
                }
            });
            socket.ErrorReceived += err => Enqueue(() =>
            {
                ErrorText = "[" + err.Code + "] " + err.Message;
                AddLog("联机错误 " + ErrorText);
            });
            socket.RoomClosed += (id, reason) => Enqueue(() =>
            {
                if (_leaving || State == NetState.Left) return;
                if (!string.IsNullOrEmpty(RoomId) && id != RoomId) return;
                State = NetState.Failed;
                ErrorText = "房间已关闭" + (string.IsNullOrEmpty(reason) ? "" : "：" + reason);
                SetStatus(ErrorText);
                AddLog(ErrorText);
            });
            socket.RoomReconnecting += ev => Enqueue(() =>
            {
                if (_leaving || State == NetState.Left) return;
                State = NetState.Reconnecting;
                SetStatus("房间重连中（第 " + (ev != null ? ev.Attempt : 1) + " 次）…");
            });
            socket.RoomReconnected += _ => Enqueue(() =>
            {
                if (_leaving || State == NetState.Left) return;
                State = NetState.Connected;
                SetStatus("已重连 · " + RoomId);
                AddLog("房间已重连");
            });
            socket.RoomMessageReceived += msg => _inbox.Enqueue(msg);
        }

        void Enqueue(Action a) => _mainQueue.Enqueue(a);

        // =========================================================== 离开
        /// <summary>主动离开房间并关闭 Socket；完成（或超时）后回调 onDone。</summary>
        public async Task LeaveAsync(bool closeOnly = false)
        {
            if (_leaving) return;
            _leaving = true;
            if (State != NetState.Left) { State = NetState.Left; SetStatus("正在离开联机…"); }
            if (!closeOnly) _mainQueue.Enqueue(() => SetStatus("正在离开联机…"));
            try { _cts?.Cancel(); } catch { }
            try
            {
                if (_room != null && _socket != null) await _room.LeaveAsync();
            }
            catch (Exception e) { Debug.LogWarning("[net] leave: " + e.Message); }
            try
            {
                if (_socket != null) await _socket.CloseAsync();
            }
            catch (Exception e) { Debug.LogWarning("[net] close: " + e.Message); }
            _room = null;
            _started = false;
            if (!closeOnly) CleanupAll();
        }

        public async void Leave()
        {
            await LeaveAsync();
            if (this != null && isActiveAndEnabled) SetStatus("已离开联机");
            if (this != null && Panel != null) Panel.OnLeft();
        }

        void CleanupAll()
        {
            foreach (var kv in _remotes)
                if (kv.Value != null) Destroy(kv.Value.gameObject);
            _remotes.Clear();
            Players.Clear();
            _rosterBuf.Clear();
            _names.Clear();
            _online.Clear();
            _pendingBuilds.Clear();
            _dismantledBeforeAck.Clear();
            _zHitCd.Clear();
            Log.Clear();
        }

        void SetStatus(string s) { StatusText = s ?? ""; }
        void AddLog(string line)
        {
            if (string.IsNullOrEmpty(line)) return;
            _mainQueue.Enqueue(() =>
            {
                Log.Add(line);
                while (Log.Count > 24) Log.RemoveAt(0);
            });
        }

        // =========================================================== 每帧
        void Update()
        {
            while (_mainQueue.TryDequeue(out var a))
            {
                try { a(); } catch (Exception e) { Debug.LogException(e); }
            }
            while (_inbox.TryDequeue(out var m))
            {
                try { HandleRoomMessage(m); } catch (Exception e) { Debug.LogWarning("[net] bad room message: " + e.Message); }
            }
            if (State != NetState.Connected || _room == null) return;
            _stateTimer -= Time.unscaledDeltaTime;
            if (_stateTimer <= 0f)
            {
                _stateTimer = StateHz;
                SendLocalState();
            }
        }

        // =========================================================== 发
        void SendHello()
        {
            if (_room == null) return;
            Send(OpHello, true, "{\"name\":\"" + EscapeJson(LocalName) + "\"}", null);
        }

        void SendLocalState()
        {
            if (_room == null || _combat == null) return;
            Vector3 pos = _combat.transform.position;
            float yaw = _combat.transform.eulerAngles.y;
            bool driving = _combat.Driving != null;
            int veh = -1;
            float vx = 0f, vy = 0f, vz = 0f, vyaw = yaw;
            if (driving)
            {
                veh = Vehicle.All.IndexOf(_combat.Driving);
                var rb = _combat.Driving.GetComponent<Rigidbody>();
                if (rb != null)
                {
                    var v = rb.velocity;
                    vx = v.x; vy = v.y; vz = v.z;
                }
                pos = _combat.Driving.transform.position;
                vyaw = _combat.Driving.transform.eulerAngles.y;
                yaw = vyaw;
            }
            bool cr = _motor != null && _motor.IsCrouching;
            float hp = _health != null ? _health.Health : 100f;
            bool dead = _health != null && _health.IsDead;
            bool downed = _health != null && _health.IsDowned;
            float downT = _health != null ? _health.DownTimer : 0f;

            _stateSeq++;
            var inv = CultureInfo.InvariantCulture;
            string json = "{\"seq\":" + _stateSeq.ToString(inv)
                + ",\"x\":" + pos.x.ToString("F2", inv)
                + ",\"y\":" + pos.y.ToString("F2", inv)
                + ",\"z\":" + pos.z.ToString("F2", inv)
                + ",\"yaw\":" + Mathf.Repeat(yaw, 360f).ToString("F1", inv)
                + ",\"cr\":" + (cr ? "true" : "false")
                + ",\"hp\":" + Mathf.Clamp(hp, 0f, 100f).ToString("F1", inv)
                + ",\"dead\":" + (dead ? "true" : "false")
                + ",\"down\":" + (downed ? "true" : "false")
                + ",\"dt\":" + Mathf.Max(0f, downT).ToString("F1", inv)
                + ",\"drv\":" + (driving ? "true" : "false")
                + ",\"veh\":" + veh.ToString(inv)
                + ",\"vx\":" + vx.ToString("F1", inv)
                + ",\"vy\":" + vy.ToString("F1", inv)
                + ",\"vz\":" + vz.ToString("F1", inv)
                + ",\"vyaw\":" + Mathf.Repeat(vyaw, 360f).ToString("F1", inv)
                + "}";
            Send(OpState, false, json, null);
        }

        /// <summary>队友已按住 E 完成拉起：让房间广播 revive 事件（被救的人自己在回调里起身）。</summary>
        public void SendRevive(string targetUid)
        {
            if (!Connected || string.IsNullOrEmpty(targetUid)) return;
            SendEvent("\"t\":\"revive\",\"to\":\"" + EscapeJson(targetUid) + "\"");
        }

        /// <summary>可靠事件：fields 是不带花括号的 JSON 字段串（已含 "t"）。</summary>
        void SendEvent(string fields)
        {
            if (_room == null || State != NetState.Connected) return;
            _evtSeq++;
            string json = "{\"seq\":" + _evtSeq.ToString(CultureInfo.InvariantCulture) + "," + fields + "}";
            Send(OpEvent, true, json, "event");
        }

        void Send(int op, bool reliable, string json, string tag)
        {
            var room = _room;
            if (room == null) return;
            try
            {
                var bytes = Encoding.UTF8.GetBytes(json);
                if (reliable) room.SendReliable(op, bytes);
                else room.SendUnreliable(op, bytes);
            }
            catch (Exception e)
            {
                Debug.LogWarning("[net] send " + (tag ?? op.ToString()) + " failed: " + e.Message);
            }
        }

        // =========================================================== 收
        void HandleRoomMessage(RoomMessage m)
        {
            if (m == null || m.Data == null || m.Data.Length == 0) return;
            if (m.OpCode < 0) return;   // 平台 state 广播（-1/-2）不参与玩法同步
            JObject j;
            try { j = JObject.Parse(Encoding.UTF8.GetString(m.Data)); }
            catch { return; }
            switch (m.OpCode)
            {
                case OutWelcome: OnWelcome(j); break;
                case OutRoster: OnRoster(j); break;
                case OutState: OnStateSnapshot(j); break;
                case OutEvent: OnEvent(j); break;
            }
        }

        void OnWelcome(JObject j)
        {
            string you = j.Value<string>("you") ?? "";
            if (!string.IsNullOrEmpty(you))
            {
                LocalUid = you;
                if (string.IsNullOrEmpty(LocalName)) LocalName = MakeName(LocalUid);
            }
            string rid = j.Value<string>("roomId") ?? "";
            if (!string.IsNullOrEmpty(rid)) RoomId = rid;
            MaxPlayers = j.Value<int?>("max") ?? MaxPlayers;

            var players = j["players"] as JArray;
            if (players != null)
            {
                foreach (var t in players)
                {
                    string u = t.Value<string>("u") ?? "";
                    string n = t.Value<string>("name") ?? "";
                    bool on = t.Value<bool?>("online") ?? true;
                    if (!string.IsNullOrEmpty(u))
                    {
                        _names[u] = string.IsNullOrEmpty(n) ? ShortName(u) : n;
                        _online[u] = on;
                    }
                    if (string.IsNullOrEmpty(u) || u == LocalUid) continue;
                    var rp = GetOrCreateRemote(u);
                    if (rp != null) ApplyRemoteFrom(rp, t, true);
                }
            }
            var builds = j["builds"] as JArray;
            if (builds != null)
            {
                foreach (var b in builds)
                    SpawnRemoteBuild(b.Value<int?>("id") ?? 0, b.Value<string>("kind") ?? "wall",
                        b.Value<float?>("x") ?? 0f, b.Value<float?>("y") ?? 0f, b.Value<float?>("z") ?? 0f,
                        b.Value<float?>("rot") ?? 0f);
            }
            RefreshRosterFromDictionaries(!players.HasValues ? null : players);
        }

        void OnRoster(JObject j)
        {
            var arr = j["players"] as JArray;
            if (arr == null) return;

            _rosterBuf.Clear();
            var seen = new HashSet<string>();
            foreach (var t in arr)
            {
                string u = t.Value<string>("u") ?? "";
                if (string.IsNullOrEmpty(u)) continue;
                string n = t.Value<string>("name") ?? "";
                bool on = t.Value<bool?>("online") ?? true;
                seen.Add(u);
                _names[u] = string.IsNullOrEmpty(n) ? ShortName(u) : n;
                _online[u] = on;
                _rosterBuf.Add(new PlayerInfo { Uid = u, Name = _names[u], Online = on });

                if (!string.IsNullOrEmpty(n) && _remotes.TryGetValue(u, out var rp) && rp != null)
                    rp.SetName(n);

                if (!on && u != LocalUid && _remotes.TryGetValue(u, out var rp2) && rp2 != null)
                {
                    AddLog("队友离线：" + _names[u]);
                    Destroy(rp2.gameObject);
                    _remotes.Remove(u);
                }
            }

            List<string> gone = null;
            foreach (var kv in _remotes)
            {
                if (seen.Contains(kv.Key)) continue;
                if (gone == null) gone = new List<string>();
                gone.Add(kv.Key);
            }
            if (gone != null)
            {
                foreach (var u in gone)
                {
                    if (_remotes.TryGetValue(u, out var rp3) && rp3 != null) Destroy(rp3.gameObject);
                    _remotes.Remove(u);
                    _online.Remove(u);
                    AddLog("队友离开：" + (_names.TryGetValue(u, out var nn) ? nn : ShortName(u)));
                }
            }
            Players.Clear();
            Players.AddRange(_rosterBuf);
        }

        void RefreshRosterFromDictionaries(JArray players)
        {
            Players.Clear();
            if (players != null)
            {
                foreach (var t in players)
                {
                    string u = t.Value<string>("u") ?? "";
                    if (string.IsNullOrEmpty(u)) continue;
                    Players.Add(new PlayerInfo
                    {
                        Uid = u,
                        Name = _names.TryGetValue(u, out var n) ? n : ShortName(u),
                        Online = _online.TryGetValue(u, out var on) ? on : true,
                    });
                }
            }
            if (Players.Count == 0)
            {
                foreach (var kv in _names)
                    Players.Add(new PlayerInfo { Uid = kv.Key, Name = kv.Value, Online = _online.TryGetValue(kv.Key, out var on) && on });
            }
        }

        void OnStateSnapshot(JObject j)
        {
            var arr = j["p"] as JArray;
            if (arr == null) return;
            foreach (var t in arr)
            {
                string u = t.Value<string>("u") ?? "";
                if (string.IsNullOrEmpty(u) || u == LocalUid) continue;
                var rp = GetOrCreateRemote(u);
                if (rp != null) ApplyRemoteFrom(rp, t, false);
            }
        }

        void ApplyRemoteFrom(RemotePlayer rp, JToken t, bool snap)
        {
            if (rp == null || t == null) return;
            var pos = new Vector3(t.Value<float?>("x") ?? 0f, t.Value<float?>("y") ?? 0f, t.Value<float?>("z") ?? 0f);
            var vel = new Vector3(t.Value<float?>("vx") ?? 0f, t.Value<float?>("vy") ?? 0f, t.Value<float?>("vz") ?? 0f);
            rp.ApplyState(
                pos,
                t.Value<float?>("yaw") ?? 0f,
                t.Value<float?>("hp") ?? 100f,
                t.Value<bool?>("dead") ?? false,
                t.Value<bool?>("cr") ?? false,
                t.Value<bool?>("drv") ?? false,
                t.Value<int?>("veh") ?? -1,
                vel,
                t.Value<float?>("vyaw") ?? 0f,
                snap,
                t.Value<bool?>("down") ?? false,
                t.Value<float?>("dt") ?? 0f);
        }

        RemotePlayer GetOrCreateRemote(string uid)
        {
            if (string.IsNullOrEmpty(uid) || uid == LocalUid) return null;
            if (_remotes.TryGetValue(uid, out var rp) && rp != null) return rp;
            if (_remotes.Count >= MaxRemotePlayers) return null;
            var go = new GameObject("Remote_" + uid);
            rp = go.AddComponent<RemotePlayer>();
            string name = _names.TryGetValue(uid, out var n) && !string.IsNullOrEmpty(n) ? n : ShortName(uid);
            rp.Init(uid, name, _host, _tagCanvas, _cam);
            _remotes[uid] = rp;
            AddLog("队友加入：" + rp.DisplayName);
            return rp;
        }

        // ---------------------------------------------------------- 事件
        void OnEvent(JObject j)
        {
            string t = j.Value<string>("t") ?? "";
            switch (t)
            {
                case "build": OnRemoteBuild(j); break;
                case "unbuild": OnRemoteUnbuild(j); break;
                case "zhit": OnRemoteZombieHit(j); break;
                case "zdead": OnRemoteZombieDied(j); break;
                case "shout": OnRemoteShout(j); break;
                case "revive": OnRemoteRevive(j); break;
            }
        }

        void OnRemoteRevive(JObject j)
        {
            string to = j.Value<string>("to") ?? "";
            if (string.IsNullOrEmpty(to)) return;
            if (to == LocalUid)
            {
                if (_health != null && _health.ReviveFromAlly(0.40f))
                    AddLog("队友把你拉了起来");
                return;
            }
            if (_remotes.TryGetValue(to, out var rp) && rp != null) rp.MarkRevivedLocally();
        }

        void OnRemoteBuild(JObject j)
        {
            int id = j.Value<int?>("id") ?? 0;
            string uid = j.Value<string>("uid") ?? "";
            int nid = j.Value<int?>("nid") ?? 0;
            string kind = j.Value<string>("kind") ?? "wall";
            float x = j.Value<float?>("x") ?? 0f;
            float y = j.Value<float?>("y") ?? 0f;
            float z = j.Value<float?>("z") ?? 0f;
            float rot = j.Value<float?>("rot") ?? 0f;
            if (id <= 0) return;

            if (uid == LocalUid)
            {
                // 自己的建造回执：把服务端编号补回本地那件
                if (_pendingBuilds.TryGetValue(nid, out var piece))
                {
                    _pendingBuilds.Remove(nid);
                    if (piece != null) piece.NetId = id;
                    if (_dismantledBeforeAck.Remove(nid))
                        SendEvent("\"t\":\"unbuild\",\"id\":" + id.ToString(CultureInfo.InvariantCulture));
                }
                return;
            }
            SpawnRemoteBuild(id, kind, x, y, z, rot);
            string who = _names.TryGetValue(uid, out var n) ? n : ShortName(uid);
            var def = BuildPiece.DefOf(kind);
            AddLog(who + " 建造了 " + def.Name);
        }

        void SpawnRemoteBuild(int id, string kind, float x, float y, float z, float rot)
        {
            if (id <= 0) return;
            if (BuildPiece.FindByNetId(id) != null) return;
            var p = BuildPiece.Make(kind, new Vector3(x, y, z), rot, _host);
            p.NetId = id;
        }

        void OnRemoteUnbuild(JObject j)
        {
            int id = j.Value<int?>("id") ?? 0;
            if (id <= 0) return;
            var p = BuildPiece.FindByNetId(id);
            if (p == null) return;
            string name = p.DisplayName;
            // 自己的件被 Room 拆掉（上限回收）时不退材料，只移除
            Destroy(p.gameObject);
            AddLog("建筑被拆除：" + name);
        }

        void OnRemoteZombieHit(JObject j)
        {
            var pos = new Vector3(j.Value<float?>("x") ?? 0f, j.Value<float?>("y") ?? 0f, j.Value<float?>("z") ?? 0f);
            float dmg = j.Value<float?>("dmg") ?? 0f;
            bool head = j.Value<bool?>("head") ?? false;
            if (dmg <= 0f) return;
            var z = FindZombieNear(pos, 3.0f, true);
            if (z == null) return;
            _applyingRemote = true;
            try { z.Hurt(dmg, head); } finally { _applyingRemote = false; }
        }

        void OnRemoteZombieDied(JObject j)
        {
            var pos = new Vector3(j.Value<float?>("x") ?? 0f, j.Value<float?>("y") ?? 0f, j.Value<float?>("z") ?? 0f);
            var z = FindZombieNear(pos, 1.8f, true);
            if (z == null) return;
            _applyingRemote = true;
            try { z.Hurt(99999f, false); } finally { _applyingRemote = false; }
        }

        void OnRemoteShout(JObject j)
        {
            string uid = j.Value<string>("uid") ?? "";
            string text = j.Value<string>("text") ?? "";
            if (string.IsNullOrEmpty(text)) return;
            string name = _names.TryGetValue(uid, out var n) && !string.IsNullOrEmpty(n) ? n : ShortName(uid);
            AddLog(name + "：" + text);
            if (_remotes.TryGetValue(uid, out var rp) && rp != null) rp.ShowBubble(text);
        }

        static Zombie FindZombieNear(Vector3 p, float radius, bool livingOnly)
        {
            Zombie best = null;
            float bestD = radius * radius;
            for (int i = 0; i < Zombie.All.Count; i++)
            {
                var z = Zombie.All[i];
                if (z == null) continue;
                if (livingOnly && z.IsDead) continue;
                Vector3 d = z.transform.position - p;
                if (Mathf.Abs(d.y) > 2.6f) continue;
                d.y = 0f;
                float sq = d.sqrMagnitude;
                if (sq <= bestD) { bestD = sq; best = z; }
            }
            return best;
        }

        // ---------------------------------------------------------- 本地玩法钩子
        void OnLocalShout(string text)
        {
            if (!Connected || string.IsNullOrEmpty(text)) return;
            AddLog(LocalName + "：" + text);
            SendEvent("\"t\":\"shout\",\"text\":\"" + EscapeJson(text) + "\"");
        }

        void OnLocalBuildPlaced(BuildPiece p)
        {
            if (!Connected || p == null) return;
            if (_pendingBuilds.Count > 64) _pendingBuilds.Clear();   // 回执丢了不留垃圾
            int nid = _nextLocalNid++;
            if (_nextLocalNid <= 0) _nextLocalNid = 1;
            _pendingBuilds[nid] = p;
            Vector3 pos = p.transform.position;
            SendEvent("\"t\":\"build\",\"nid\":" + nid.ToString(CultureInfo.InvariantCulture)
                + ",\"kind\":\"" + EscapeJson(p.Kind) + "\""
                + ",\"x\":" + F2(pos.x) + ",\"y\":" + F2(pos.y) + ",\"z\":" + F2(pos.z)
                + ",\"rot\":" + F2(p.transform.eulerAngles.y));
        }

        void OnLocalBuildDismantled(BuildPiece p)
        {
            if (!Connected || p == null) return;
            if (p.NetId > 0)
            {
                SendEvent("\"t\":\"unbuild\",\"id\":" + p.NetId.ToString(CultureInfo.InvariantCulture));
                return;
            }
            // 还没收到回执就被拆了：等回执到的时候补发 unbuild
            foreach (var kv in _pendingBuilds)
            {
                if (kv.Value == p)
                {
                    _dismantledBeforeAck.Add(kv.Key);
                    break;
                }
            }
        }

        void OnZombieHurt(Zombie z, float dmg, bool head)
        {
            if (_applyingRemote || !Connected || z == null) return;
            if (dmg < 0.5f) return;   // 流血 Tick 那种零碎伤害不逐跳广播
            float now = Time.unscaledTime;
            int key = z.GetInstanceID();
            if (_zHitCd.TryGetValue(key, out float last) && now - last < 0.2f) return;
            if (_zHitCd.Count > 256) _zHitCd.Clear();
            _zHitCd[key] = now;
            Vector3 p = z.transform.position;
            SendEvent("\"t\":\"zhit\",\"x\":" + F2(p.x) + ",\"y\":" + F2(p.y) + ",\"z\":" + F2(p.z)
                + ",\"dmg\":" + dmg.ToString("F1", CultureInfo.InvariantCulture)
                + ",\"head\":" + (head ? "true" : "false"));
        }

        void OnZombieDied(Zombie z)
        {
            if (_applyingRemote || !Connected || z == null) return;
            Vector3 p = z.transform.position;
            SendEvent("\"t\":\"zdead\",\"x\":" + F2(p.x) + ",\"y\":" + F2(p.y) + ",\"z\":" + F2(p.z));
        }

        // =========================================================== 工具
        static string F2(float v) => v.ToString("F2", CultureInfo.InvariantCulture);

        static string EscapeJson(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            var sb = new StringBuilder(s.Length + 8);
            for (int i = 0; i < s.Length; i++)
            {
                char c = s[i];
                switch (c)
                {
                    case '\\': sb.Append("\\\\"); break;
                    case '"': sb.Append("\\\""); break;
                    case '\n': sb.Append("\\n"); break;
                    case '\r': sb.Append("\\r"); break;
                    case '\t': sb.Append("\\t"); break;
                    default:
                        if (c < 0x20) sb.Append("\\u").Append(((int)c).ToString("x4"));
                        else sb.Append(c);
                        break;
                }
            }
            return sb.ToString();
        }
    }
}
