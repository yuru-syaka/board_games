using System;

namespace BoardGames.GhostTrend
{
    /// <summary>人間(P0)対 CPU(P1..)。CPU の手は View が演出を挟んでから PlayCpuTurn で進める。</summary>
    public sealed class LocalCpuMatch : ITrendMatch
    {
        // 人の席（ほかの席はすべて CPU）
        public const int Human = 0;

        // ルール、乱数、CPU、本当の局面
        readonly TrendRules _rules = new TrendRules();
        readonly Random _rng;
        readonly int _playerCount;
        TrendCpu _cpu;
        TrendState _state;

        // 自分の席はいつも人の席
        public int LocalPlayer => Human;
        // 遊ぶ人数
        public int PlayerCount => _playerCount;
        public MatchSnapshot Snapshot { get; private set; }
        // 局面が変わったとき
        public event Action<MatchSnapshot> SnapshotChanged;

        public LocalCpuMatch(Random rng, int playerCount)
        {
            // 人数が正しいか確かめる
            if (!TrendLogic.IsValidPlayerCount(playerCount)) throw new ArgumentOutOfRangeException(nameof(playerCount));
            _rng = rng ?? new Random();
            _playerCount = playerCount;
        }

        // 人以外の手番なら CPU の手番
        public bool IsCpuTurn => _state != null && !_state.Result.IsOver && _state.CurrentPlayer != Human;

        // 対局ごとに CPU を作り直し、最初の局面を配る
        public void StartNewGame()
        {
            _cpu = new TrendCpu(new Random(_rng.Next()));
            _state = TrendSetup.CreateRandom(_rng, _playerCount);
            Publish();
        }

        // 人の手番で、合法な手だけを指す
        public void SubmitLocalMove(TrendMove move)
        {
            if (_state == null || _state.Result.IsOver || _state.CurrentPlayer != Human) return;
            if (!_rules.IsLegal(_state, move)) return;
            _state = _rules.ApplyMove(_state, move);
            Publish();
        }

        // 手番の CPU に、その席から見える局面だけを渡して選ばせる
        public void PlayCpuTurn()
        {
            if (!IsCpuTurn) return;
            var move = _cpu.ChooseMove(TrendPlayerView.Create(_state, _state.CurrentPlayer));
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
