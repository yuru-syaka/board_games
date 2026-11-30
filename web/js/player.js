/* プロフィールのページ（/player/?id=<ユーザー ID>）。API から読んで表を作る（ステップ 5-4）。
   マイページからも同じ形の表を作るので、表を作る関数を window.boardpiaStatsRows として出しておく。 */
(function () {
  'use strict';
  const EN = (document.documentElement.lang || '').startsWith('en'); // 英語のページ（/en/）か
  // 言語の切り替え（EN / JA）のリンクに、今のページの ?id= や ?game= を引き継ぐ
  const langLink = document.querySelector('.site-nav .lang-switch a');
  if (langLink && location.search) langLink.href = langLink.getAttribute('href').split('?')[0] + location.search;

  /** ゲームごとの成績の行を tbody に入れる（ゲームは一覧の順。ランキングへのリンク付き）。 */
  function statsRows(tbody, games) {
    const byId = {};
    (games || []).forEach(function (g) { byId[g.game] = g; });
    let count = 0;
    window.BOARDPIA_GAMES.forEach(function (game) {
      const s = byId[game.id];
      if (!s) return;
      count++;
      const tr = document.createElement('tr');
      const nameCell = document.createElement('td');
      nameCell.className = 'name';
      const link = document.createElement('a');
      link.href = (EN ? '/en/ranking/?game=' : '/ranking/?game=') + game.id;
      link.textContent = game.name;
      nameCell.appendChild(link);
      tr.appendChild(nameCell);
      [s.ratedGames > 0 ? String(s.rating) : '－', s.ratedGames, s.games, s.wins, s.losses, s.draws].forEach(function (v, i) {
        const td = document.createElement('td');
        if (i === 0) td.className = 'rating';
        td.textContent = String(v);
        tr.appendChild(td);
      });
      tbody.appendChild(tr);
    });
    return count;
  }
  window.boardpiaStatsRows = statsRows;

  const status = document.getElementById('player-status');
  if (!status) return; // マイページから読み込まれたとき（表を作る関数だけを使う）

  const heading = document.getElementById('player-name');
  const table = document.getElementById('player-table');
  const body = document.getElementById('player-body');
  const id = new URLSearchParams(location.search).get('id') || '';

  async function load() {
    if (!/^[0-9A-Za-z-]{1,64}$/.test(id)) {
      status.textContent = EN ? 'Player not found.' : 'プレイヤーが見つかりません。';
      return;
    }
    let res;
    try {
      const r = await fetch('/api/players/' + encodeURIComponent(id), { headers: { Accept: 'application/json' } });
      res = { status: r.status, data: await r.json().catch(function () { return null; }) };
    } catch (e) {
      res = { status: 0, data: null };
    }
    if (res.status !== 200 || !res.data) {
      status.textContent = EN ? 'Could not load the profile. Please wait a moment and reload the page.' : 'プロフィールを読み込めませんでした。時間をおいて、ページを読み込み直してください。';
      status.classList.add('error');
      return;
    }
    const player = res.data.player;
    if (!player) {
      status.textContent = EN ? 'Player not found (the account may have been deleted).' : 'プレイヤーが見つかりません（アカウントが削除された可能性があります）。';
      return;
    }
    const name = player.name || window.BOARDPIA_NO_NAME;
    heading.textContent = name;
    document.title = EN ? name + ' - Profile - BOARD PIA' : name + ' のプロフィール - BOARD PIA';
    if (statsRows(body, player.games) === 0) {
      status.textContent = EN ? 'No online games yet.' : 'まだオンライン対戦の記録がありません。';
      return;
    }
    status.hidden = true;
    table.hidden = false;
  }

  load();
})();
