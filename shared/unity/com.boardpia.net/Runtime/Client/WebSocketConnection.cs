using System;
#if UNITY_WEBGL && !UNITY_EDITOR
using System.Runtime.InteropServices;
#else
using System.Collections.Concurrent;
using System.Net.WebSockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
#endif

namespace BoardGames.Net
{
    // 接続の状態（切れている・つないでいる途中・つながっている）
    public enum SocketState
    {
        Closed,
        Connecting,
        Open,
    }

    /// <summary>
    /// テキストだけを送受信する WebSocket。
    /// - WebGL のビルドでは、ブラウザの WebSocket を使う(BoardPiaWebSocket.jslib)。
    /// - エディターでは .NET の ClientWebSocket を使う(エディターでも本物のサーバーにつないで確かめられる)。
    /// 届いた出来事は、持ち主が毎フレーム Update() を呼んだときに、メインスレッドでイベントとして通知する。
    /// </summary>
    public sealed class WebSocketConnection : ITextSocket
    {
        // 今の接続の状態
        public SocketState State { get; private set; } = SocketState.Closed;

        public event Action Opened;
        public event Action<string> MessageReceived;
        /// <summary>切れた(理由。自分で閉じたときも呼ばれる)。</summary>
        public event Action<string> Closed;

        // つなぎ始める（切れているときだけ）
        public void Connect(string url)
        {
            if (State != SocketState.Closed) return;
            State = SocketState.Connecting;
            ConnectNative(url);
        }

        // つながっているときだけ送る
        public bool Send(string message) => State == SocketState.Open && SendNative(message);

        // 自分から切る
        public void Close() => CloseNative();

        // 後片付け（ブラウザ側の接続も捨てる）
        public void Dispose() => ReleaseNative();

        /// <summary>届いた出来事を通知する。持ち主の Update から毎フレーム呼ぶ。</summary>
        public void Update()
        {
            // たまった出来事を 1 つずつ取り出す（先頭の 1 文字が種類: o=つながった、m=メッセージ、c=切れた）
            while (TryNextEvent(out var ev))
            {
                switch (ev[0])
                {
                    case 'o':
                        State = SocketState.Open;
                        Opened?.Invoke();
                        break;
                    case 'm':
                        MessageReceived?.Invoke(ev.Substring(1));
                        break;
                    case 'c':
                        // すでに切れたと知らせていれば、二度は知らせない
                        if (State == SocketState.Closed) break;
                        State = SocketState.Closed;
                        Closed?.Invoke(ev.Substring(1));
                        break;
                }
            }
        }

#if UNITY_WEBGL && !UNITY_EDITOR
        // ---------- ブラウザ(jslib) ----------

        // ブラウザ側の WebSocket を操作する関数（BoardPiaWebSocket.jslib）
        [DllImport("__Internal")] static extern int BoardPiaWs_Connect(string url);
        [DllImport("__Internal")] static extern int BoardPiaWs_Send(int id, string text);
        [DllImport("__Internal")] static extern void BoardPiaWs_Close(int id);
        [DllImport("__Internal")] static extern void BoardPiaWs_Release(int id);
        [DllImport("__Internal")] static extern string BoardPiaWs_Next(int id);

        // ブラウザ側の接続の番号（0 はまだない）
        int _id;

        // 前の接続を捨ててから、新しくつなぐ
        void ConnectNative(string url)
        {
            if (_id != 0) BoardPiaWs_Release(_id);
            _id = BoardPiaWs_Connect(url);
        }

        bool SendNative(string message) => _id != 0 && BoardPiaWs_Send(_id, message) == 1;

        void CloseNative()
        {
            if (_id != 0) BoardPiaWs_Close(_id);
        }

        void ReleaseNative()
        {
            if (_id != 0) BoardPiaWs_Release(_id);
            _id = 0;
            State = SocketState.Closed;
        }

        // ブラウザ側にたまった出来事を 1 つもらう
        bool TryNextEvent(out string ev)
        {
            ev = _id != 0 ? BoardPiaWs_Next(_id) : null;
            return !string.IsNullOrEmpty(ev);
        }
#else
        // ---------- エディター(.NET の ClientWebSocket) ----------

        // 接続ごとに新しく作る(前の接続の受信ループが、あとから古い出来事を入れないように)
        ConcurrentQueue<string> _events = new ConcurrentQueue<string>();
        ClientWebSocket _socket;
        CancellationTokenSource _cancel;

        // 前の接続を片付けてから、裏のスレッドで接続と受信を続ける
        void ConnectNative(string url)
        {
            ReleaseSocket();
            _socket = new ClientWebSocket();
            _cancel = new CancellationTokenSource();
            var socket = _socket;
            var token = _cancel.Token;
            var events = _events = new ConcurrentQueue<string>();
            Task.Run(async () =>
            {
                try
                {
                    // つながったら「o」を積む
                    await socket.ConnectAsync(new Uri(url), token);
                    events.Enqueue("o");
                    var buffer = new byte[8192];
                    var text = new StringBuilder();
                    // 切れるまで受信を続け、メッセージの終わりまでそろったら「m」で積む
                    while (socket.State == WebSocketState.Open)
                    {
                        var result = await socket.ReceiveAsync(new ArraySegment<byte>(buffer), token);
                        if (result.MessageType == WebSocketMessageType.Close)
                        {
                            events.Enqueue("c" + (int)(result.CloseStatus ?? WebSocketCloseStatus.Empty));
                            return;
                        }
                        text.Append(Encoding.UTF8.GetString(buffer, 0, result.Count));
                        if (!result.EndOfMessage) continue;
                        events.Enqueue("m" + text);
                        text.Clear();
                    }
                    // 受信ループを抜けたら「c」（切れた）を積む
                    events.Enqueue("c" + socket.State);
                }
                catch (Exception e)
                {
                    events.Enqueue("c" + e.Message);
                }
            });
        }

        // つながっていなければ送らない
        bool SendNative(string message)
        {
            var socket = _socket;
            if (socket == null || socket.State != WebSocketState.Open) return false;
            var bytes = Encoding.UTF8.GetBytes(message);
            // 送信は 1 つずつ順に(ClientWebSocket は同時に 2 つ送れない)
            lock (socket)
            {
                socket.SendAsync(new ArraySegment<byte>(bytes), WebSocketMessageType.Text, true, CancellationToken.None).Wait();
            }
            return true;
        }

        // 相手に「閉じる」と伝える（受信ループが終わり「c」が積まれる）
        void CloseNative()
        {
            var socket = _socket;
            if (socket == null || socket.State != WebSocketState.Open) return;
            socket.CloseOutputAsync(WebSocketCloseStatus.NormalClosure, "", CancellationToken.None);
        }

        void ReleaseNative()
        {
            ReleaseSocket();
            State = SocketState.Closed;
        }

        // 受信を止めて接続を捨て、出来事の列も新しくする
        void ReleaseSocket()
        {
            _cancel?.Cancel();
            _socket?.Dispose();
            _socket = null;
            _cancel = null;
            _events = new ConcurrentQueue<string>();
        }

        // 裏のスレッドが積んだ出来事を 1 つ取り出す
        bool TryNextEvent(out string ev) => _events.TryDequeue(out ev);
#endif
    }
}
