using System.Text;
using NarrowEscape.Core;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

namespace NarrowEscape.UI
{
    /// <summary>
    /// 联机状态条 + 详情面板（F7 开关）。
    ///
    /// 顶部中间一条小药丸：连接中 / 房间号 + 人数 / 重连中 / 断开；
    /// 展开是详情：房间信息、队友列表（在线/离线/自己）、最近的联机事件（喊话、建造、拆建、进出），
    /// 以及「离开联机」返回主菜单。面板打开时走 UiFocus 停输入，关闭后还原。
    /// </summary>
    public sealed class NetPanel : MonoBehaviour
    {
        Net.NetManager _net;
        Canvas _canvas;
        GameObject _pill, _root, _panel;
        Image _pillBg, _pillDot;
        Text _pillText, _stateText, _roomText, _playersText, _logText;
        Image _dim;
        bool _open;
        float _refresh;
        bool _leaveToMenu;

        void Awake()
        {
            _canvas = UiKit.Canvas("UI_Net", 104);
            _canvas.transform.SetParent(transform, false);
            Build();
        }

        void Build()
        {
            var root = _canvas.transform;

            // ------------------------------------------------ 顶部状态药丸
            var pillRt = UiKit.Rect(root, "Pill", new Vector2(0.5f, 1f), new Vector2(0.5f, 1f),
                                    new Vector2(0.5f, 1f), new Vector2(0f, -12f), new Vector2(420f, 32f));
            _pill = pillRt.gameObject;
            _pillBg = pillRt.gameObject.AddComponent<Image>();
            _pillBg.sprite = UiKit.RoundSprite;
            _pillBg.type = Image.Type.Sliced;
            _pillBg.color = new Color(0.045f, 0.05f, 0.055f, 0.78f);
            _pillBg.raycastTarget = false;

            _pillDot = UiKit.Image(pillRt, "Dot", UiKit.Good);
            _pillDot.rectTransform.anchorMin = new Vector2(0f, 0.5f);
            _pillDot.rectTransform.anchorMax = new Vector2(0f, 0.5f);
            _pillDot.rectTransform.pivot = new Vector2(0.5f, 0.5f);
            _pillDot.rectTransform.anchoredPosition = new Vector2(18f, 0f);
            _pillDot.rectTransform.sizeDelta = new Vector2(8f, 8f);

            _pillText = UiKit.Label(pillRt, "Text", "", 13, UiKit.Text, TextAnchor.MiddleLeft);
            _pillText.rectTransform.anchorMin = Vector2.zero;
            _pillText.rectTransform.anchorMax = Vector2.one;
            _pillText.rectTransform.offsetMin = new Vector2(32f, 0f);
            _pillText.rectTransform.offsetMax = new Vector2(-12f, 0f);

            // ------------------------------------------------ 详情面板
            var full = UiKit.Stretch(root, "Detail", 0f);
            _root = full.gameObject;
            _dim = full.gameObject.AddComponent<Image>();
            _dim.color = new Color(0.02f, 0.025f, 0.025f, 0.66f);
            _dim.raycastTarget = true;

            var panel = UiKit.Panel(full, "Box", new Vector2(580f, 440f));
            _panel = panel.gameObject;
            _dim.raycastTarget = true;
            var block = panel.gameObject.GetComponent<Image>();
            if (block != null) block.raycastTarget = true;

            var title = UiKit.Label(panel, "Title", "联 机 合 作", 24, UiKit.Text, TextAnchor.UpperLeft);
            title.rectTransform.anchorMin = new Vector2(0f, 1f);
            title.rectTransform.anchorMax = new Vector2(0f, 1f);
            title.rectTransform.pivot = new Vector2(0f, 1f);
            title.rectTransform.anchoredPosition = new Vector2(26f, -20f);
            title.rectTransform.sizeDelta = new Vector2(360f, 34f);

            _stateText = UiKit.Label(panel, "State", "", 13, UiKit.Accent, TextAnchor.UpperLeft);
            _stateText.rectTransform.anchorMin = new Vector2(0f, 1f);
            _stateText.rectTransform.anchorMax = new Vector2(1f, 1f);
            _stateText.rectTransform.pivot = new Vector2(0f, 1f);
            _stateText.rectTransform.anchoredPosition = new Vector2(28f, -60f);
            _stateText.rectTransform.sizeDelta = new Vector2(-56f, 20f);

            _roomText = UiKit.Label(panel, "Room", "", 13, UiKit.TextDim, TextAnchor.UpperLeft);
            _roomText.rectTransform.anchorMin = new Vector2(0f, 1f);
            _roomText.rectTransform.anchorMax = new Vector2(1f, 1f);
            _roomText.rectTransform.pivot = new Vector2(0f, 1f);
            _roomText.rectTransform.anchoredPosition = new Vector2(28f, -82f);
            _roomText.rectTransform.sizeDelta = new Vector2(-56f, 20f);

            var sep = UiKit.HLine(panel, -110f, 0f);
            sep.rectTransform.anchorMin = new Vector2(0f, 1f);
            sep.rectTransform.anchorMax = new Vector2(1f, 1f);
            sep.rectTransform.offsetMin = new Vector2(24f, -111f);
            sep.rectTransform.offsetMax = new Vector2(-24f, -110f);

            var pTitle = UiKit.Label(panel, "PTitle", "队  友", 12, UiKit.TextDim, TextAnchor.UpperLeft);
            pTitle.rectTransform.anchorMin = new Vector2(0f, 1f);
            pTitle.rectTransform.anchorMax = new Vector2(0f, 1f);
            pTitle.rectTransform.pivot = new Vector2(0f, 1f);
            pTitle.rectTransform.anchoredPosition = new Vector2(28f, -122f);
            pTitle.rectTransform.sizeDelta = new Vector2(160f, 18f);

            _playersText = UiKit.Label(panel, "Players", "", 15, UiKit.Text, TextAnchor.UpperLeft);
            _playersText.rectTransform.anchorMin = new Vector2(0f, 1f);
            _playersText.rectTransform.anchorMax = new Vector2(1f, 1f);
            _playersText.rectTransform.pivot = new Vector2(0f, 1f);
            _playersText.rectTransform.anchoredPosition = new Vector2(28f, -146f);
            _playersText.rectTransform.sizeDelta = new Vector2(-56f, 96f);
            _playersText.lineSpacing = 1.25f;

            var lTitle = UiKit.Label(panel, "LTitle", "最 近 事 件", 12, UiKit.TextDim, TextAnchor.UpperLeft);
            lTitle.rectTransform.anchorMin = new Vector2(0f, 1f);
            lTitle.rectTransform.anchorMax = new Vector2(0f, 1f);
            lTitle.rectTransform.pivot = new Vector2(0f, 1f);
            lTitle.rectTransform.anchoredPosition = new Vector2(28f, -258f);
            lTitle.rectTransform.sizeDelta = new Vector2(200f, 18f);

            _logText = UiKit.Label(panel, "Log", "", 13, UiKit.TextDim, TextAnchor.UpperLeft);
            _logText.rectTransform.anchorMin = new Vector2(0f, 1f);
            _logText.rectTransform.anchorMax = new Vector2(1f, 1f);
            _logText.rectTransform.pivot = new Vector2(0f, 1f);
            _logText.rectTransform.anchoredPosition = new Vector2(28f, -280f);
            _logText.rectTransform.sizeDelta = new Vector2(-56f, 88f);
            _logText.lineSpacing = 1.15f;

            var leaveBtn = UiKit.TextButton(panel, "离开联机", 150f, 40f, OnLeaveClicked, 16);
            var lrt = (RectTransform)leaveBtn.transform;
            lrt.anchorMin = new Vector2(0f, 0f);
            lrt.anchorMax = new Vector2(0f, 0f);
            lrt.pivot = new Vector2(0f, 0f);
            lrt.anchoredPosition = new Vector2(26f, 22f);
            lrt.sizeDelta = new Vector2(150f, 40f);

            var closeBtn = UiKit.TextButton(panel, "关闭  F7", 130f, 40f, Close, 16);
            var crt = (RectTransform)closeBtn.transform;
            crt.anchorMin = new Vector2(1f, 0f);
            crt.anchorMax = new Vector2(1f, 0f);
            crt.pivot = new Vector2(1f, 0f);
            crt.anchoredPosition = new Vector2(-26f, 22f);
            crt.sizeDelta = new Vector2(130f, 40f);

            _root.SetActive(false);
            _pill.SetActive(false);
        }

        public void Bind(Net.NetManager net)
        {
            _net = net;
        }

        public bool IsOpen => _open;

        public void Open()
        {
            if (_open) return;
            _open = true;
            _root.SetActive(true);
            UiFocus.Push();
            Time.timeScale = 0f;
            Refresh(true);
        }

        public void Close()
        {
            if (!_open) return;
            _open = false;
            _root.SetActive(false);
            UiFocus.Pop();
            Time.timeScale = 1f;
        }

        void OnLeaveClicked()
        {
            Close();
            _leaveToMenu = true;
            if (_net != null) _net.Leave();
            else OnLeft();
        }

        /// <summary>NetManager 离开房间完成后的回调。</summary>
        public void OnLeft()
        {
            if (!_leaveToMenu) { Refresh(true); return; }
            _leaveToMenu = false;
            Time.timeScale = 1f;
            UiFocus.ResetAll();
            Music.EnterMenu();
            SceneManager.LoadScene("MainMenu");
        }

        void Update()
        {
            if (_net == null) return;
            bool active = _net.State != Net.NetManager.NetState.Idle;
            if (_pill.activeSelf != active) _pill.SetActive(active);
            if (!active)
            {
                if (_open) Close();
                return;
            }

            if (Input.GetKeyDown(KeyCode.F7))
            {
                if (_open) Close();
                else if (!UiFocus.Blocking) Open();
            }

            _refresh -= Time.unscaledDeltaTime;
            if (_refresh <= 0f)
            {
                _refresh = 0.2f;
                Refresh(false);
            }
        }

        void Refresh(bool force)
        {
            if (_net == null) return;
            var st = _net.State;
            int online = 0;
            for (int i = 0; i < _net.Players.Count; i++)
                if (_net.Players[i].Online) online++;

            Color dot;
            string pill;
            switch (st)
            {
                case Net.NetManager.NetState.Connecting:
                    dot = UiKit.Accent;
                    pill = string.IsNullOrEmpty(_net.StatusText) ? "联机连接中…" : _net.StatusText;
                    break;
                case Net.NetManager.NetState.Connected:
                    dot = UiKit.Good;
                    pill = "联机 · 房间 " + _net.RoomId + " · " + Mathf.Max(online, 1) + "/" + _net.MaxPlayers + " 人 · F7";
                    break;
                case Net.NetManager.NetState.Reconnecting:
                    dot = UiKit.Accent;
                    pill = "联机重连中… · " + _net.RoomId;
                    break;
                case Net.NetManager.NetState.Failed:
                    dot = UiKit.Danger;
                    pill = "联机断开 · F7 查看";
                    break;
                case Net.NetManager.NetState.Left:
                    dot = UiKit.TextDim;
                    pill = "已离开联机";
                    break;
                default:
                    dot = UiKit.TextDim;
                    pill = "";
                    break;
            }
            _pillDot.color = dot;
            UiKit.SetText(_pillText, pill);

            if (!_open && !force) return;

            string stateLine = _net.StatusText;
            if (!string.IsNullOrEmpty(_net.ErrorText) && st == Net.NetManager.NetState.Failed)
                stateLine = "连接失败：" + _net.ErrorText;
            if (string.IsNullOrEmpty(stateLine)) stateLine = st.ToString();
            UiKit.SetText(_stateText, stateLine);
            _stateText.color = st == Net.NetManager.NetState.Failed ? UiKit.Danger
                             : st == Net.NetManager.NetState.Connected ? UiKit.Good
                             : UiKit.Accent;
            UiKit.SetText(_roomText, "房间 " + (string.IsNullOrEmpty(_net.RoomId) ? "—" : _net.RoomId)
                                    + "  ·  匹配 " + Net.NetManager.MatchKey
                                    + "  ·  " + Mathf.Max(online, st == Net.NetManager.NetState.Connected ? 1 : 0) + "/" + _net.MaxPlayers + " 人"
                                    + "  ·  你：" + (_net.LocalUid == "" ? "—" : _net.LocalName + " (" + _net.LocalUid + ")"));

            var sb = new StringBuilder();
            for (int i = 0; i < _net.Players.Count; i++)
            {
                var p = _net.Players[i];
                bool me = p.Uid == _net.LocalUid;
                sb.Append(p.Online ? "● " : "○ ")
                  .Append(p.Name)
                  .Append(me ? "  （你）" : "")
                  .Append(p.Online ? "" : "  · 离线")
                  .Append('\n');
            }
            if (sb.Length == 0) sb.Append("等待队友…");
            UiKit.SetText(_playersText, sb.ToString().TrimEnd('\n'));

            var logSb = new StringBuilder();
            int from = Mathf.Max(0, _net.Log.Count - 6);
            for (int i = from; i < _net.Log.Count; i++)
                logSb.Append(_net.Log[i]).Append('\n');
            if (logSb.Length == 0) logSb.Append("还没有事件（喊叫 / 建造 / 队友进出会显示在这里）");
            UiKit.SetText(_logText, logSb.ToString().TrimEnd('\n'));
        }
    }
}
