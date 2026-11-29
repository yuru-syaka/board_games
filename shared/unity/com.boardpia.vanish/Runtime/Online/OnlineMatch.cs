using System;

namespace BoardGames.Vanish.Online
{
    /// <summary>
    /// オンライン対局(ホスト権威型)。ホスト = P0 が正式な局面を持ち、ゲスト = P1 から届いた手を検証して適用し、
    /// 新しい局面を送り返す。ゲストは受け取った局面を表示するだけ。
    /// サーバー(AWS)が局面を持つときは、両プレイヤーともゲストとして動き、席(P0 / P1)はサーバーが決める。
    /// </summary>
    public sealed class OnlineMatch : IVanishMatch, IDisposable
    {
        // ホストとゲストの席の番号
        public const int HostPlayer = 0;
        public const int GuestPlayer = 1;

        // 通信、ルール、新しい対局に使う乱数、ゲストの席
        readonly IMatchTransport _transport;
        readonly VanishRules _rules = new VanishRules();
        readonly Random _rng;
        readonly int _guestPlayer = GuestPlayer;

        // ホストか（サーバー対戦ではいつもゲスト）
        public bool IsHost { get; }
        /// <summary>この画面で操作するプレイヤー(ホスト = 0、ゲスト = 1。サーバー対戦ではサーバーが決めた席)。</summary>
        public int LocalPlayer => IsHost ? HostPlayer : _guestPlayer;
        // 今の局面（隠し情報がないので、両者とも同じものを持つ）
        public VanishState State { get; private set; }

        // 自分・相手が再戦を希望しているか
        public bool LocalWantsRematch { get; private set; }
        public bool OpponentWantsRematch { get; private set; }

        // 局面が変わったとき・再戦の希望が変わったとき
        public event Action<VanishState> StateChanged;
        public event Action RematchStateChanged;
        /// <summary>壊れた・想定外のメッセージを受け取った(内容は破棄される)。</summary>
        public event Action<string> ProtocolError;

        // ホストとゲストの 2 人で直接つなぐときに作る
        public OnlineMatch(IMatchTransport transport, bool isHost, Random rng = null)
        {
            _transport = transport ?? throw new ArgumentNullException(nameof(transport));
            IsHost = isHost;
            _rng = rng ?? new Random();
            _transport.MessageReceived += OnMessage;
        }

        /// <summary>
        /// サーバーが局面を持つ対戦のゲストとして作る。localPlayer はサーバーが割り当てた席(0 か 1)。
        /// 手と再戦の希望をサーバーへ送り、サーバーから届いた局面を表示する。
        /// </summary>
        public OnlineMatch(IMatchTransport transport, int localPlayer)
            : this(transport, false)
        {
            // 席は 0 か 1 だけ
            if (localPlayer != 0 && localPlayer != 1) throw new ArgumentOutOfRangeException(nameof(localPlayer));
            _guestPlayer = localPlayer;
        }

        // メッセージの受け取りをやめる
        public void Dispose() => _transport.MessageReceived -= OnMessage;

        /// <summary>ホストが新しい対局を始める(先手はランダム)。</summary>
        public void StartNewGame()
        {
            if (!IsHost) throw new InvalidOperationException("Only the host can start a game");
            // 再戦の希望を消して、新しい局面を両者に配る
            LocalWantsRematch = false;
            OpponentWantsRematch = false;
            Publish(VanishState.Initial(_rng.Next(2)));
            RematchStateChanged?.Invoke();
        }

        // 自分の手を指す（指せない手なら false）。ホストはその場で指し、ゲストはホストへ送る
        public bool SubmitMove(VanishMove move)
        {
            if (State == null || State.Result.IsOver || State.CurrentPlayer != LocalPlayer) return false;
            if (!_rules.IsLegal(State, move)) return false;

            if (IsHost) Publish(_rules.ApplyMove(State, move));
            else _transport.Send(VanishNetProtocol.EncodeMove(move)); // 最終判断はホスト
            return true;
        }

        /// <summary>再戦を希望する。双方が希望したらホストが新しい対局を始める。</summary>
        public void RequestRematch()
        {
            if (State == null || !State.Result.IsOver || LocalWantsRematch) return;
            LocalWantsRematch = true;
            _transport.Send(VanishNetProtocol.EncodeRematch());
            RematchStateChanged?.Invoke();
            if (IsHost && OpponentWantsRematch) StartNewGame();
        }

        // 届いたメッセージを種類ごとに扱う
        void OnMessage(string message)
        {
            switch (VanishNetProtocol.KindOf(message))
            {
                // ゲスト: 届いた局面を表示する
                case NetMessageKind.Snapshot when !IsHost:
                    if (!VanishNetProtocol.TryDecodeSnapshot(message, out var state))
                    {
                        ProtocolError?.Invoke("invalid snapshot");
                        return;
                    }
                    // 手数 0 の局面は新しい対局なので、再戦の希望を消す
                    if (state.Ply == 0 && state.LastMove == null)
                    {
                        LocalWantsRematch = false;
                        OpponentWantsRematch = false;
                        RematchStateChanged?.Invoke();
                    }
                    State = state;
                    StateChanged?.Invoke(state);
                    break;

                // ホスト: ゲストの手を確かめて指す
                case NetMessageKind.Move when IsHost:
                    if (!VanishNetProtocol.TryDecodeMove(message, out var move))
                    {
                        ProtocolError?.Invoke("invalid move message");
                        return;
                    }
                    if (State == null || State.Result.IsOver || State.CurrentPlayer != GuestPlayer || !_rules.IsLegal(State, move))
                    {
                        // 手番違い・非合法: 現在の局面を送り直して同期を取り直す
                        ProtocolError?.Invoke("rejected move " + move);
                        if (State != null) _transport.Send(VanishNetProtocol.EncodeSnapshot(State));
                        return;
                    }
                    Publish(_rules.ApplyMove(State, move));
                    break;

                // 相手が再戦を希望した（両者そろえばホストが始める）
                case NetMessageKind.Rematch:
                    if (State == null || !State.Result.IsOver) return;
                    OpponentWantsRematch = true;
                    RematchStateChanged?.Invoke();
                    if (IsHost && LocalWantsRematch) StartNewGame();
                    break;

                // 知らない・役割に合わないメッセージ
                default:
                    ProtocolError?.Invoke("unexpected message");
                    break;
            }
        }

        /// <summary>ホスト: 局面を更新してゲストへ送る。</summary>
        void Publish(VanishState state)
        {
            State = state;
            _transport.Send(VanishNetProtocol.EncodeSnapshot(state));
            StateChanged?.Invoke(state);
        }
    }
}
