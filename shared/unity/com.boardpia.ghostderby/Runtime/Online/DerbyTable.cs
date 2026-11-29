using System;
using System.Collections.Generic;
using System.Linq;
using BoardGames.Core;

namespace BoardGames.GhostDerby.Online
{
    /// <summary>
    /// サーバーの 1 対局。全席が人間(2〜5 人)で始まり、途中で抜けた・戻らなかった・時間切れが続いた席だけ CPU が代わる。
    /// CPU の決定は、その席の番になったらすぐに進める。CPU の乱数は「種 + 手数」から作るので、
    /// サーバーが「種 + 手の一覧(CPU に代わった時点も含む)」から作り直しても同じ局面になる。
    /// Unity とサーバー(BoardGames.Server の GhostDerbyEngine)の両方で使う。
    /// </summary>
    public sealed class DerbyTable
    {
        /// <summary>時間切れの自動の手が続いて、この回数になったら CPU に代わる。</summary>
        public const int TimeoutStrikesToTakeover = 3;

        // ルール、乱数の種、CPU が代わった席
        readonly DerbyRules _rules = new DerbyRules();
        readonly int _seed;
        readonly bool[] _cpu;
        // CPU に代わった順(早く抜けた人ほど順位が下)
        readonly List<int> _takeoverOrder = new List<int>();
        DerbyState _state;

        // 人数と種から最初の局面を作る
        public DerbyTable(int playerCount, int seed)
        {
            if (!DerbyLogic.IsValidPlayerCount(playerCount)) throw new ArgumentOutOfRangeException(nameof(playerCount));
            _seed = seed;
            _cpu = new bool[playerCount];
            _state = DerbySetup.CreateRandom(new Random(seed), playerCount);
        }

        // 今の局面、人数、終わったか
        public DerbyState State => _state;
        public int PlayerCount => _state.PlayerCount;
        public bool IsOver => _state.Result.IsOver;

        /// <summary>今の手番の席(人間の番だけになる。終局後は -1)。</summary>
        public int CurrentSeat => IsOver ? -1 : _state.CurrentPlayer;

        // その席を CPU が代わっているか
        public bool IsCpu(int seat) => seat >= 0 && seat < _cpu.Length && _cpu[seat];

        // 人の席の数
        public int HumanCount => _cpu.Count(c => !c);

        /// <summary>
        /// 席ごとの順位(0 = 1 位)。人間の席はコインの多い順(同じなら 1 着を当てた回数の多い順)で、どちらも同じなら同じ順位。
        /// CPU に代わった席は人間より下で、早く代わった席ほど下。終局前は今のコインで数える。
        /// </summary>
        public IReadOnlyList<int> Ranks
        {
            get
            {
                var ranks = new int[PlayerCount];
                var humans = Enumerable.Range(0, PlayerCount).Where(s => !_cpu[s]).ToList();
                foreach (int s in humans)
                    ranks[s] = humans.Count(o => Better(_state.Players[o], _state.Players[s]));
                int next = humans.Count;
                for (int i = _takeoverOrder.Count - 1; i >= 0; i--) ranks[_takeoverOrder[i]] = next++;
                return ranks;
            }
        }

        /// <summary>サーバー向けの勝敗: 1 位が 1 人ならその席の勝ち、1 位が並んだら引き分け。</summary>
        public GameResult SeatResult
        {
            get
            {
                if (!IsOver) return GameResult.Ongoing;
                var ranks = Ranks;
                var first = Enumerable.Range(0, PlayerCount).Where(s => ranks[s] == 0).ToList();
                return first.Count == 1 ? GameResult.WinFor(first[0]) : GameResult.Draw;
            }
        }

        /// <summary>seat の席の手を検証して適用し、CPU の席の番が続けば進める。手番違い・非合法・CPU の席なら false。</summary>
        public bool TryApply(int seat, DerbyMove move)
        {
            if (IsOver || seat < 0 || seat >= PlayerCount || _cpu[seat] || _state.CurrentPlayer != seat || !_rules.IsLegal(_state, move))
                return false;
            _state = _rules.ApplyMove(_state, move);
            RunCpus();
            return true;
        }

        /// <summary>以後その席を CPU が代わる。その席の番なら、すぐに進める。</summary>
        public bool Takeover(int seat)
        {
            if (IsOver || seat < 0 || seat >= PlayerCount || _cpu[seat]) return false;
            _cpu[seat] = true;
            _takeoverOrder.Add(seat);
            RunCpus();
            return true;
        }

        /// <summary>時間切れの席の代わりに指す手(適用はしない)。CPU と同じ考え方で選ぶ。</summary>
        public bool TryGetAutoMove(int seat, out DerbyMove move)
        {
            move = default;
            if (IsOver || seat < 0 || seat >= PlayerCount || _cpu[seat] || _state.CurrentPlayer != seat) return false;
            move = CpuMove();
            return true;
        }

        /// <summary>seat の席に送る局面(NetProtocol の "S|…")。</summary>
        public string SnapshotFor(int seat) => DerbyNetProtocol.EncodeSnapshot(MatchSnapshot.For(_state, seat));

        // CPU の手を選ぶ（乱数は「種 + 手数」から作るので、作り直しても同じ手になる）
        DerbyMove CpuMove()
        {
            var cpu = new DerbyCpu(new Random(unchecked(_seed * 486187739 + _state.Ply * 7919 + 17)));
            return cpu.ChooseMove(DerbyPlayerView.Create(_state, _state.CurrentPlayer));
        }

        // コインが多いか、同じなら 1 着を当てた回数が多いか
        static bool Better(DerbyPlayer a, DerbyPlayer b) =>
            a.Coins > b.Coins || (a.Coins == b.Coins && a.Hits > b.Hits);

        // CPU の席の番が続くあいだ、CPU に指させる
        void RunCpus()
        {
            while (!_state.Result.IsOver && _state.CurrentPlayer >= 0 && _cpu[_state.CurrentPlayer])
                _state = _rules.ApplyMove(_state, CpuMove());
        }
    }
}
