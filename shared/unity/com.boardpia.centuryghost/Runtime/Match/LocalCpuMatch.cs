using System;

namespace BoardGames.CenturyGhost
{
    /// <summary>人間(P0)対 CPU(P1)。CPU の手は View が演出を挟んでから PlayCpuTurn で進める。</summary>
    public sealed class LocalCpuMatch : ICenturyMatch
    {
        // 人と CPU の席
        public const int Human = 0;
        public const int Cpu = 1;

        // ルール、乱数、CPU、本当の局面
        readonly CenturyRules _rules = new CenturyRules();
        readonly Random _rng;
        CenturyCpu _cpu;
        CenturyState _state;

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
            _cpu = new CenturyCpu(new Random(_rng.Next()));
            _state = CenturySetup.CreateRandom(_rng);
            Publish();
        }

        // 人の手番で、合法な手だけを指す
        public void SubmitLocalMove(CenturyMove move)
        {
            if (_state == null || _state.Result.IsOver || _state.CurrentPlayer != Human) return;
            if (!_rules.IsLegal(_state, move)) return;
            _state = _rules.ApplyMove(_state, move);
            Publish();
        }

        // CPU の手番なら、CPU にその席から見える局面だけを渡して手を選ばせる
        public void PlayCpuTurn()
        {
            if (!IsCpuTurn) return;
            var move = _cpu.ChooseMove(CenturyPlayerView.Create(_state, Cpu));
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
