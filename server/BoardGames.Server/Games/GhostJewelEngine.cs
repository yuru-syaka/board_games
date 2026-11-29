using System.Diagnostics.CodeAnalysis;
using BoardGames.Core;
using BoardGames.GhostJewel;
using BoardGames.GhostJewel.Online;

namespace BoardGames.Server.Games;

/// <summary>
/// ゴースト・ジュエル。全席が人間（2〜4 人）の多人数の部屋で遊ぶ（GameServer.Table.cs）。
/// 途中で抜けた・戻らなかった・時間切れが続いた席だけ、CPU が代わる（JewelTable）。
/// 局面は席ごとに伏せて送る（相手が山札から予約したカード・山札の並び）。勝敗は点の順位（同点ならカードが少ない人）。
/// </summary>
public sealed class GhostJewelEngine : IGameEngine
{
    // ゲームの ID
    public const string GameId = "ghostjewel";

    public string Id => GameId;

    // 最少の人数
    public int MinSeats => JewelLogic.MinPlayers;

    // 最大の人数
    public int MaxSeats => JewelLogic.MaxPlayers;

    /// <summary>人数の指定がないとき（テストなど）は 2 人。</summary>
    public IGameSession Start(int seed) => StartTable(seed, 2);

    // seats 人の対局を、種から始める
    public ITableSession StartTable(int seed, int seats) => new Session(new JewelTable(seats, seed));

    // shared の 1 対局（Table）を、サーバーの形に合わせる
    sealed class Session : ITableSession
    {
        // shared の 1 対局
        readonly JewelTable _table;

        // 対局を受け取る
        public Session(JewelTable table) => _table = table;

        // 終わったか
        public bool IsOver => _table.IsOver;

        // 勝敗
        public GameResult Result => _table.SeatResult;

        // 今の手番の席
        public int CurrentPlayer => _table.CurrentSeat;

        // 人数
        public int Seats => _table.PlayerCount;

        // 席ごとの順位
        public IReadOnlyList<int> Ranks => _table.Ranks;

        // その席を CPU が代わっているか
        public bool IsCpu(int seat) => _table.IsCpu(seat);

        // その席を CPU に代わってもらう
        public bool Takeover(int seat) => _table.Takeover(seat);

        // 時間切れの席の代わりの手を、メッセージの形で返す
        public bool TryGetAutoMove(int seat, [NotNullWhen(true)] out string? moveMessage)
        {
            moveMessage = null;
            if (!_table.TryGetAutoMove(seat, out var move)) return false;
            moveMessage = JewelNetProtocol.EncodeMove(move);
            return true;
        }

        // 手のメッセージを読み、確かめて指す（保存用に整えた手も返す）
        public bool TryApply(int seat, string moveMessage, [NotNullWhen(true)] out string? normalizedMove)
        {
            normalizedMove = null;
            if (!JewelNetProtocol.TryDecodeMove(moveMessage, out var move) || !_table.TryApply(seat, move)) return false;
            normalizedMove = JewelNetProtocol.EncodeMove(move);
            return true;
        }

        // その席に送る局面
        public string SnapshotFor(int seat) => _table.SnapshotFor(seat);
    }
}
