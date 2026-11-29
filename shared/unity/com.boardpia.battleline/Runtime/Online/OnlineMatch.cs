using System;

namespace BoardGames.BattleLine.Online
{
    /// <summary>
    /// オンライン対局(ホスト権威型)。ホスト = P0 が完全な局面を持ち、ゲスト = P1 から届いた手を検証して適用し、
    /// ゲストにはホストの手札と山札の順番を伏せた局面だけを送る。ゲストは受け取った局面を表示するだけ。
    /// サーバー(AWS)が局面を持つときは、両プレイヤーともゲストとして動き、席(P0 / P1)はサーバーが決める。
    /// </summary>
    public sealed class OnlineMatch : IBattleLineMatch, IDisposable
    {
        // ホストとゲストの席の番号
        public const int HostPlayer = 0;
        public const int GuestPlayer = 1;

        // 通信、ルール、新しい対局に使う乱数、ゲストの席
        readonly IMatchTransport _transport;
        readonly BattleLineRules _rules = new BattleLineRules();
        readonly Random _rng;
        readonly int _guestPlayer = GuestPlayer;
        BattleLineState _state; // ホストだけが持つ

        // ホストか（サーバー対戦ではいつもゲスト）
        public bool IsHost { get; }
        // 自分の席
        public int LocalPlayer => IsHost ? HostPlayer : _guestPlayer;
        // 画面に出す今の局面（自分から見えるものだけ）
        public MatchSnapshot Snapshot { get; private set; }

        // 自分・相手が再戦を希望しているか
        public bool LocalWantsRematch { get; private set; }
        public bool OpponentWantsRematch { get; private set; }

        // 局面が変わったとき・再戦の希望が変わったとき
        public event Action<MatchSnapshot> SnapshotChanged;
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

        /// <summary>ホストが新しい対局を始める(配札・先手はランダム)。</summary>
        public void StartNewGame()
        {
            if (!IsHost) throw new InvalidOperationException("Only the host can start a game");
            _state = BattleLineSetup.CreateRandom(_rng);
            // 再戦の希望を消して、新しい局面を両者に配る
            LocalWantsRematch = false;
            OpponentWantsRematch = false;
            Broadcast();
            RematchStateChanged?.Invoke();
        }

        // 自分の手を指す（終わっている・自分の手番でないときは何もしない）
        public void SubmitLocalMove(BattleLineMove move)
        {
            if (Snapshot == null || Snapshot.Result.IsOver || Snapshot.CurrentPlayer != LocalPlayer) return;

            // ホストはその場で確かめて指す
            if (IsHost)
            {
                TryApply(move, HostPlayer);
            }
            else
            {
                // 自分の視点で合法でなければ送らない(最終判断はホスト)
                if (!Snapshot.View.GetLegalMoves().Contains(move)) return;
                _transport.Send(BattleLineNetProtocol.EncodeMove(move));
            }
        }

        /// <summary>再戦を希望する。双方が希望したらホストが新しい対局を始める。</summary>
        public void RequestRematch()
        {
            if (Snapshot == null || !Snapshot.Result.IsOver || LocalWantsRematch) return;
            LocalWantsRematch = true;
            _transport.Send(BattleLineNetProtocol.EncodeRematch());
            RematchStateChanged?.Invoke();
            if (IsHost && OpponentWantsRematch) StartNewGame();
        }

        // 届いたメッセージを種類ごとに扱う
        void OnMessage(string message)
        {
            switch (BattleLineNetProtocol.KindOf(message))
            {
                // ゲスト: 届いた局面を表示する（自分の席あてでなければ捨てる）
                case NetMessageKind.Snapshot when !IsHost:
                    if (!BattleLineNetProtocol.TryDecodeSnapshot(message, out var snapshot) || snapshot.Viewer != LocalPlayer)
                    {
                        ProtocolError?.Invoke("invalid snapshot");
                        return;
                    }
                    // 新しい対局が始まったら再戦の希望を消す
                    if (snapshot.IsNewGame)
                    {
                        LocalWantsRematch = false;
                        OpponentWantsRematch = false;
                        RematchStateChanged?.Invoke();
                    }
                    Snapshot = snapshot;
                    SnapshotChanged?.Invoke(snapshot);
                    break;

                // ホスト: ゲストの手を確かめて指す
                case NetMessageKind.Move when IsHost:
                    if (!BattleLineNetProtocol.TryDecodeMove(message, out var move))
                    {
                        ProtocolError?.Invoke("invalid move message");
                        return;
                    }
                    if (!TryApply(move, GuestPlayer))
                    {
                        // 手番違い・非合法: 現在の局面を送り直して同期を取り直す
                        ProtocolError?.Invoke("rejected move " + move);
                        if (_state != null) _transport.Send(BattleLineNetProtocol.EncodeSnapshot(MatchSnapshot.For(_state, GuestPlayer)));
                    }
                    break;

                // 相手が再戦を希望した（両者そろえばホストが始める）
                case NetMessageKind.Rematch:
                    if (Snapshot == null || !Snapshot.Result.IsOver) return;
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

        // 手番と合法かを確かめてから指し、局面を配る
        bool TryApply(BattleLineMove move, int player)
        {
            if (_state == null || _state.Result.IsOver || _state.CurrentPlayer != player) return false;
            if (!_rules.IsLegal(_state, move)) return false;
            _state = _rules.ApplyMove(_state, move);
            Broadcast();
            return true;
        }

        // ゲストには伏せた局面を送り、自分の画面には自分から見た局面を出す
        void Broadcast()
        {
            _transport.Send(BattleLineNetProtocol.EncodeSnapshot(MatchSnapshot.For(_state, GuestPlayer)));
            Snapshot = MatchSnapshot.For(_state, HostPlayer);
            SnapshotChanged?.Invoke(Snapshot);
        }
    }
}
