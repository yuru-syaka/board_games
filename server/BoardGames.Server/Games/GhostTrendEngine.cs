using System.Diagnostics.CodeAnalysis;
using BoardGames.Core;
using BoardGames.GhostTrend;
using BoardGames.GhostTrend.Online;

namespace BoardGames.Server.Games;

/// <summary>
/// ゴースト・トレンド。全席が人間（3〜5 人）の多人数の部屋で遊ぶ（GameServer.Table.cs）。
/// 途中で抜けた・戻らなかった・時間切れが続いた席だけ、CPU が代わる（TrendTable）。
/// 局面は席ごとに伏せて送る（相手の手札・所持金・伏せた入札額）。勝敗は最後の所持金の順位。
/// </summary>
public sealed class GhostTrendEngine : IGameEngine
{
    // ゲームの ID
    public const string GameId = "ghosttrend";

    public string Id => GameId;

    // 最少の人数
    public int MinSeats => TrendLogic.MinPlayers;

    // 最大の人数
    public int MaxSeats => TrendLogic.MaxPlayers;

    /// <summary>人数の指定がないとき（テストなど）は 4 人。</summary>
    public IGameSession Start(int seed) => StartTable(seed, 4);

    // seats 人の対局を、種から始める
    public ITableSession StartTable(int seed, int seats) => new Session(new TrendTable(seats, seed));

    // shared の 1 対局（Table）を、サーバーの形に合わせる
    sealed class Session : ITableSession
    {
        // shared の 1 対局
        readonly TrendTable _table;

        // 対局を受け取る
        public Session(TrendTable table) => _table = table;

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
            moveMessage = TrendNetProtocol.EncodeMove(move);
            return true;
        }

        // 手のメッセージを読み、確かめて指す（保存用に整えた手も返す）
        public bool TryApply(int seat, string moveMessage, [NotNullWhen(true)] out string? normalizedMove)
        {
            normalizedMove = null;
            if (!TrendNetProtocol.TryDecodeMove(moveMessage, out var move) || !_table.TryApply(seat, move)) return false;
            normalizedMove = TrendNetProtocol.EncodeMove(move);
            return true;
        }

        // その席に送る局面
        public string SnapshotFor(int seat) => _table.SnapshotFor(seat);
    }
}
