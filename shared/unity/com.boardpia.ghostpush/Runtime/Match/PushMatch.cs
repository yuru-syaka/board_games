using System;
using BoardGames.Core;

namespace BoardGames.GhostPush
{
    /// <summary>
    /// 画面に渡す局面。隠す情報はないので、状態そのものと「誰の画面か」だけを持つ。
    /// </summary>
    public sealed class MatchSnapshot
    {
        // 局面と、だれから見たものか
        public PushState State { get; }
        public int Viewer { get; }

        // 局面の値をそのまま見せる近道
        public GameResult Result => State.Result;
        public EndReason EndReason => State.EndReason;
        public int CurrentPlayer => State.CurrentPlayer;
        public int Ply => State.Ply;
        public PushMove? LastMove => State.LastMove;
        // 自分の手番か
        public bool IsMyTurn => !Result.IsOver && CurrentPlayer == Viewer;
        // 新しい対局の最初の局面か
        public bool IsNewGame => Ply == 0 && LastMove == null;

        public MatchSnapshot(PushState state, int viewer)
        {
            State = state ?? throw new ArgumentNullException(nameof(state));
            if (viewer != 0 && viewer != 1) throw new ArgumentOutOfRangeException(nameof(viewer));
            Viewer = viewer;
        }

        // 局面と視点から作る
        public static MatchSnapshot For(PushState state, int viewer) => new MatchSnapshot(state, viewer);
    }

    /// <summary>
    /// 画面から見た 1 対局。画面は Snapshot を描き、自分の手を SubmitLocalMove で送るだけ。
    /// 相手の手(CPU・オンライン)は SnapshotChanged で届く。
    /// </summary>
    public interface IPushMatch
    {
        // 自分の席、今の局面、局面が変わったとき、自分の手を指す
        int LocalPlayer { get; }
        MatchSnapshot Snapshot { get; }
        event Action<MatchSnapshot> SnapshotChanged;
        void SubmitLocalMove(PushMove move);
    }

    /// <summary>人間(P0)対 CPU(P1)。CPU の手は画面が演出を挟んでから PlayCpuTurn で進める。</summary>
    public sealed class LocalCpuMatch : IPushMatch
    {
        // 人と CPU の席
        public const int Human = 0;
        public const int Cpu = 1;

        // ルール、乱数、CPU の強さ、CPU、本当の局面
        readonly PushRules _rules = new PushRules();
        readonly Random _rng;
        readonly int _depth;
        PushCpu _cpu;
        PushState _state;

        // 自分の席はいつも人の席
        public int LocalPlayer => Human;
        public MatchSnapshot Snapshot { get; private set; }
        // 局面が変わったとき
        public event Action<MatchSnapshot> SnapshotChanged;

        /// <param name="depth">CPU が何手先まで読むか(強さ)</param>
        public LocalCpuMatch(Random rng, int depth = PushCpu.DefaultDepth)
        {
            _rng = rng ?? new Random();
            _depth = depth;
        }

        // CPU の手番か
        public bool IsCpuTurn => _state != null && !_state.Result.IsOver && _state.CurrentPlayer == Cpu;

        // 対局ごとに CPU を作り直し、最初の局面を配る
        public void StartNewGame()
        {
            _cpu = new PushCpu(new Random(_rng.Next()), _depth);
            _state = PushSetup.CreateRandom(_rng);
            Publish();
        }

        // 人の手番で、合法な手だけを指す
        public void SubmitLocalMove(PushMove move)
        {
            if (_state == null || _state.Result.IsOver || _state.CurrentPlayer != Human) return;
            if (!_rules.IsLegal(_state, move)) return;
            _state = _rules.ApplyMove(_state, move);
            Publish();
        }

        // CPU の手番なら、CPU が選んだ手を指す
        public void PlayCpuTurn()
        {
            if (!IsCpuTurn) return;
            _state = _rules.ApplyMove(_state, _cpu.ChooseMove(_state));
            Publish();
        }

        // 人から見た局面を画面に知らせる
        void Publish()
        {
            Snapshot = MatchSnapshot.For(_state, Human);
            SnapshotChanged?.Invoke(Snapshot);
        }
    }
}
