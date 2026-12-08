using System;

namespace BoardGames.GhostLantern.Online
{
    /// <summary>
    /// オンライン対局(サーバー権威型)。全席が人間(3〜5 人)で、途中で抜けた席だけサーバーの CPU が代わる。
    /// この画面はサーバーが決めた席(0〜4)のゲストとして、手と再戦の希望を送り、届いた局面を表示するだけ。
    /// </summary>
    public sealed class OnlineMatch : ILanternMatch, IDisposable
    {
        // サーバーとの通信
        readonly IMatchTransport _transport;

        // 自分の席
        public int LocalPlayer { get; }
        // 画面に出す今の局面（自分から見えるものだけ）
        public MatchSnapshot Snapshot { get; private set; }

        // 自分・ほかの人が再戦を希望しているか
        public bool LocalWantsRematch { get; private set; }
        public bool OpponentWantsRematch { get; private set; }

        // 局面が変わったとき・再戦の希望が変わったとき
        public event Action<MatchSnapshot> SnapshotChanged;
        public event Action RematchStateChanged;
        /// <summary>壊れた・想定外のメッセージを受け取った(内容は破棄される)。</summary>
        public event Action<string> ProtocolError;

        public OnlineMatch(IMatchTransport transport, int localPlayer)
        {
            _transport = transport ?? throw new ArgumentNullException(nameof(transport));
            // 席はゲームの最大人数まで
            if (localPlayer < 0 || localPlayer >= LanternLogic.MaxPlayers) throw new ArgumentOutOfRangeException(nameof(localPlayer));
            LocalPlayer = localPlayer;
            _transport.MessageReceived += OnMessage;
        }

        // メッセージの受け取りをやめる
        public void Dispose() => _transport.MessageReceived -= OnMessage;

        // 自分の手を送る（自分の見えている局面で指せない手は送らない）
        public void SubmitLocalMove(LanternMove move)
        {
            if (Snapshot == null || !Snapshot.View.IsLegal(move)) return; // 最終判断はサーバー
            _transport.Send(LanternNetProtocol.EncodeMove(move));
        }

        /// <summary>再戦を希望する。つながっている全員が希望したらサーバーが新しい対局を始める。</summary>
        public void RequestRematch()
        {
            if (Snapshot == null || !Snapshot.Result.IsOver || LocalWantsRematch) return;
            LocalWantsRematch = true;
            _transport.Send(LanternNetProtocol.EncodeRematch());
            RematchStateChanged?.Invoke();
        }

        void OnMessage(string message)
        {
            // 届いたメッセージを種類ごとに扱う
            switch (LanternNetProtocol.KindOf(message))
            {
                // 届いた局面を表示する（自分の席あてでなければ捨てる）
                case NetMessageKind.Snapshot:
                    if (!LanternNetProtocol.TryDecodeSnapshot(message, out var snapshot) || snapshot.View.Viewer != LocalPlayer)
                    {
                        ProtocolError?.Invoke("invalid snapshot");
                        return;
                    }
                    // 新しい対局が始まったら再戦の希望を消す
                    if (MatchSnapshot.StartsNewGame(Snapshot, snapshot))
                    {
                        LocalWantsRematch = false;
                        OpponentWantsRematch = false;
                        RematchStateChanged?.Invoke();
                    }
                    Snapshot = snapshot;
                    SnapshotChanged?.Invoke(snapshot);
                    break;

                // ほかの人が再戦を希望した
                case NetMessageKind.Rematch:
                    if (Snapshot == null || !Snapshot.Result.IsOver) return;
                    OpponentWantsRematch = true;
                    RematchStateChanged?.Invoke();
                    break;

                // 知らないメッセージ
                default:
                    ProtocolError?.Invoke("unexpected message");
                    break;
            }
        }
    }
}
