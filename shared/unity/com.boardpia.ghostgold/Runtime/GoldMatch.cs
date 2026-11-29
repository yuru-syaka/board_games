using System;
using BoardGames.Core;

namespace BoardGames.GhostGold
{
    /// <summary>画面に出してよい情報だけをまとめた、あるプレイヤー視点の局面。</summary>
    public sealed class MatchSnapshot
    {
        // 見えている局面
        public GoldPlayerView View { get; }
        // 見えている局面の値をそのまま見せる近道
        public int PlayerCount => View.PlayerCount;
        public int CurrentPlayer => View.CurrentPlayer;
        public int Ply => View.Ply;
        public GameResult Result => View.Result;
        // 新しい対局の最初の局面か
        public bool IsNewGame => View.Ply == 0;

        public MatchSnapshot(GoldPlayerView view)
        {
            View = view;
        }

        /// <summary>next が新しい対局の局面か(手数が戻った・終局のあとに終局していない局面が来た)。</summary>
        public static bool StartsNewGame(MatchSnapshot previous, MatchSnapshot next) =>
            previous == null ? next.IsNewGame : next.Ply < previous.Ply || (previous.Result.IsOver && !next.Result.IsOver);

        // 局面から、その席の見えている局面を作る
        public static MatchSnapshot For(GoldState state, int viewer) => new MatchSnapshot(GoldPlayerView.Create(state, viewer));
    }

    /// <summary>画面から見た 1 対局。View は Snapshot を描画し、自分の手を SubmitLocalMove で送るだけ。</summary>
    public interface IGoldMatch
    {
        // 自分の席、今の局面、局面が変わったとき、自分の手を指す
        int LocalPlayer { get; }
        MatchSnapshot Snapshot { get; }
        event Action<MatchSnapshot> SnapshotChanged;
        void SubmitLocalMove(GoldMove move);
    }

    /// <summary>人間(P0)対 CPU(P1..)。CPU の決定は View が演出を挟んでから PlayCpuTurn で進める。</summary>
    public sealed class LocalCpuMatch : IGoldMatch
    {
        // 人の席（ほかの席はすべて CPU）
        public const int Human = 0;

        // ルール、乱数、人数、席ごとの CPU、本当の局面
        readonly GoldRules _rules = new GoldRules();
        readonly Random _rng;
        readonly int _playerCount;
        GoldCpu[] _cpus;
        GoldState _state;

        // 自分の席はいつも人の席、人数
        public int LocalPlayer => Human;
        public int PlayerCount => _playerCount;
        public MatchSnapshot Snapshot { get; private set; }
        // 局面が変わったとき
        public event Action<MatchSnapshot> SnapshotChanged;

        public LocalCpuMatch(Random rng, int playerCount)
        {
            // 人数が正しいか確かめる
            if (!GoldLogic.IsValidPlayerCount(playerCount)) throw new ArgumentOutOfRangeException(nameof(playerCount));
            _rng = rng ?? new Random();
            _playerCount = playerCount;
        }

        // 人以外の番なら CPU の番
        public bool IsCpuTurn => _state != null && !_state.Result.IsOver && _state.CurrentPlayer != Human;

        // 席ごとに CPU を作り、最初の局面を配る
        public void StartNewGame()
        {
            _cpus = new GoldCpu[_playerCount];
            for (int p = 1; p < _playerCount; p++) _cpus[p] = new GoldCpu(new Random(_rng.Next()));
            _state = GoldSetup.CreateRandom(_rng, _playerCount);
            Publish();
        }

        // 人の番で、合法な手だけを指す
        public void SubmitLocalMove(GoldMove move)
        {
            if (_state == null || _state.Result.IsOver || _state.CurrentPlayer != Human) return;
            if (!_rules.IsLegal(_state, move)) return;
            _state = _rules.ApplyMove(_state, move);
            Publish();
        }

        /// <summary>
        /// CPU の決定を、次の 1 枚がめくられる(または夜・対局が終わる)か、あなたの番になるまで進める。
        /// CPU の決定は公開まで見えないので、1 人ずつ見せる必要はない。
        /// </summary>
        public void PlayCpuTurn()
        {
            if (!IsCpuTurn) return;
            int path = _state.Path.Count, night = _state.Night;
            while (IsCpuTurn)
            {
                int p = _state.CurrentPlayer;
                _state = _rules.ApplyMove(_state, _cpus[p].ChooseMove(GoldPlayerView.Create(_state, p)));
                if (_state.Path.Count != path || _state.Night != night) break;
            }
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
