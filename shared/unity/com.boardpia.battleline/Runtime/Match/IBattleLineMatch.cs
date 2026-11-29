using System;

namespace BoardGames.BattleLine
{
    /// <summary>
    /// 画面から見た 1 対局。View は Snapshot を描画し、自分の行動を SubmitLocalMove で送るだけ。
    /// 相手の行動(CPU・オンライン)は SnapshotChanged で届く。
    /// </summary>
    public interface IBattleLineMatch
    {
        /// <summary>この画面で操作するプレイヤー(0 または 1)。</summary>
        int LocalPlayer { get; }

        /// <summary>最新の局面。対局開始前は null。</summary>
        MatchSnapshot Snapshot { get; }

        // 局面が変わったとき（自分の手・相手の手・新しい対局）
        event Action<MatchSnapshot> SnapshotChanged;

        /// <summary>自分の行動を送る。手番でない・非合法の行動は無視される。</summary>
        void SubmitLocalMove(BattleLineMove move);
    }
}
