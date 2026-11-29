using System;

namespace BoardGames.BattleLine
{
    /// <summary>人間(P0)対 CPU(P1)。CPU の行動は View が演出を挟んでから PlayCpuTurn で 1 つずつ進める。</summary>
    public sealed class LocalCpuMatch : IBattleLineMatch
    {
        // 人と CPU の席
        public const int Human = 0;
        public const int Cpu = 1;

        // ルール、乱数、CPU、本当の局面
        readonly BattleLineRules _rules = new BattleLineRules();
        readonly Random _rng;
        BattleLineCpu _cpu;
        BattleLineState _state;

        // 自分の席はいつも人の席
        public int LocalPlayer => Human;
        public MatchSnapshot Snapshot { get; private set; }
        // 局面が変わったとき
        public event Action<MatchSnapshot> SnapshotChanged;

        public LocalCpuMatch(Random rng)
        {
            _rng = rng ?? new Random();
        }

        // CPU の手番か
        public bool IsCpuTurn => _state != null && !_state.Result.IsOver && _state.CurrentPlayer == Cpu;

        // 対局ごとに CPU を作り直し、最初の局面を配る
        public void StartNewGame()
        {
            _cpu = new BattleLineCpu(new Random(_rng.Next()));
            _state = BattleLineSetup.CreateRandom(_rng);
            Publish();
        }

        // 人の手番で、合法な手だけを指す
        public void SubmitLocalMove(BattleLineMove move)
        {
            if (_state == null || _state.Result.IsOver || _state.CurrentPlayer != Human) return;
            if (!_rules.IsLegal(_state, move)) return;
            _state = _rules.ApplyMove(_state, move);
            Publish();
        }

        /// <summary>CPU の行動を 1 つ進める(出す・引く・偵察の各段階は別々に呼ぶ)。</summary>
        public void PlayCpuTurn()
        {
            if (!IsCpuTurn) return;
            var move = _cpu.ChooseMove(BattleLinePlayerView.Create(_state, Cpu));
            _state = _rules.ApplyMove(_state, move);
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
