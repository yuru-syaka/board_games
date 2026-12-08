/* =========================================================================
   game-list.js … 14 本のゲームの一覧（ランキング・プロフィール・マイページで使う。ステップ 5-4）
   -------------------------------------------------------------------------
   - id   … 対戦サーバー・API でのゲームの ID（server/BoardGames.Server/Games と同じ）
   - name … 画面に出す名前
   - slug … 紹介ページ（/games/<slug>.html）とプレイページ（/play/<slug>/）の名前
   ゲームを足したら、ここにも足す。
   ゴースト・トレンドは 3〜5 人の多人数の部屋で遊ぶが、レートとランキングは人数で分けず 1 つ（ID は ghosttrend）。
   ========================================================================= */
window.BOARDPIA_GAMES = [
  { id: 'vanish', name: 'ゴースト・マルバツゲーム', en: 'Ghost Tic-Tac-Toe', slug: 'ghost-tic-tac-toe' },
  { id: 'gobblet', name: 'ゴースト・ゴブル', en: 'Ghost Gobble', slug: 'ghost-gobble' },
  { id: 'geister', name: 'ゴースト・ブラフ', en: 'Ghost Bluff', slug: 'ghost-bluff' },
  { id: 'quarto', name: 'ゴースト・クアルト', en: 'Ghost Quarto', slug: 'ghost-quarto' },
  { id: 'battleline', name: 'ゴースト・ライン', en: 'Ghost Line', slug: 'ghost-line' },
  { id: 'centuryghost', name: 'センチュリー・ゴースト', en: 'Century Ghost', slug: 'century-ghost' },
  { id: 'ghostreversa', name: 'ゴースト・リバーサ', en: 'Ghost Reversa', slug: 'ghost-reversa' },
  { id: 'ghosttrend', name: 'ゴースト・トレンド', en: 'Ghost Trend', slug: 'ghost-trend' },
  { id: 'ghostjewel', name: 'ゴースト・ジュエル', en: 'Ghost Jewel', slug: 'ghost-jewel' },
  { id: 'ghostsecret', name: 'ゴースト・シークレット', en: 'Ghost Secret', slug: 'ghost-secret' },
  { id: 'ghostgold', name: 'ゴースト・ゴールド', en: 'Ghost Gold', slug: 'ghost-gold' },
  { id: 'ghostderby', name: 'ゴースト・ダービー', en: 'Ghost Derby', slug: 'ghost-derby' },
  { id: 'ghostpush', name: 'ゴースト・プッシュ', en: 'Ghost Push', slug: 'ghost-push' },
  { id: 'ghostlantern', name: 'ゴースト・ランタン', en: 'Ghost Lantern', slug: 'ghost-lantern' },
];

// 英語のページ（/en/）では、名前を英語にする
if ((document.documentElement.lang || '').startsWith('en')) window.BOARDPIA_GAMES.forEach(function (g) { g.name = g.en; });

/** ゲームの ID から一覧の 1 件を探す（無ければ null）。 */
window.boardpiaGame = function (id) {
  return window.BOARDPIA_GAMES.find(function (g) { return g.id === id; }) || null;
};

/** 名前を決めていない人の表示名。 */
window.BOARDPIA_NO_NAME = (document.documentElement.lang || '').startsWith('en') ? 'No name' : '名前未設定';
