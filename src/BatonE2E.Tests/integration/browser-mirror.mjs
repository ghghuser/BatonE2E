// 元＋ミラー＋Chromium: ミラー経由の再生・登録外の扱い・フェイルオーバー・ミラーが視聴ページを出さないことの確認。
// 使い方: node browser-mirror.mjs <元の視聴URL> <password> <listed|any> <ミラーのhost:port> <ミラーの視聴URL>
import { chromium } from 'playwright';

const [base, pw, phase, mHost, mUrl] = process.argv.slice(2);
const browser = await chromium.launch({ headless: true, args: ['--autoplay-policy=no-user-gesture-required'] });
let failed = false;
const check = (name, ok) => { console.log(`${ok ? 'OK  ' : 'NG  '}${name}`); if (!ok) failed = true; };

// 1回の視聴を試す。opt.dialog = 'accept' | 'dismiss'（確認ダイアログの扱い）。
async function session(label, url, opt = {}) {
  const ctx = await browser.newContext();
  const page = await ctx.newPage();
  const wss = []; const dialogs = []; const logs = [];
  page.on('websocket', (w) => wss.push(w.url()));
  page.on('console', (m) => logs.push('console: ' + m.text()));
  page.on('pageerror', (e) => logs.push('pageerror: ' + e.message));
  page.on('dialog', async (d) => { dialogs.push(d.message()); if (opt.dialog === 'accept') await d.accept(); else await d.dismiss(); });
  const until = async (fn, ms) => { const end = Date.now() + ms; while (Date.now() < end) { if (await page.evaluate(fn)) return true; await page.waitForTimeout(250); } return false; };
  await page.goto(url);
  await page.fill('#pw', opt.pw ?? pw);
  await page.click('#go');
  const r = { page, wss, dialogs, logs, until, label };
  if (opt.wrong) {
    r.wrong = await until(() => document.getElementById('err').textContent.includes('パスワードが違います'), 30000);
  } else {
    r.played = await until(() => document.getElementById('a').currentTime > 1.5, 45000);
  }
  r.via = await page.evaluate(() => document.getElementById('via').textContent);
  return r;
}
const done = async (r) => { if (failed) console.log(`  [${r.label}] ` + r.logs.join(' | ') + ' ws=' + r.wss.join(',')); await r.page.context().close(); };

try {
  // ミラー自身は既定で視聴ページを配信しない（暗号文のWebSocketだけ）
  const res = await fetch(mUrl);
  check('ミラーは視聴ページを配信しない（404）', res.status === 404);

  if (phase === 'listed') {
    // 登録順（不通→ミラー）で、不通を飛ばしてミラー経由で再生できる
    let r = await session('登録ミラー', base);
    check('登録ミラーのうち不通を飛ばし、ミラー経由で再生が進む', r.played && r.via.includes(mHost));
    check('ミラー経由の表示に「ミラー経由で受信中」', r.via.includes('ミラー経由で受信中'));
    await done(r);

    r = await session('#mで登録済みミラー', base + '#m=' + encodeURIComponent('ws://' + mHost + '/live-abc_mirror-1/ws'));
    check('#m=で指定した登録済みミラー経由で再生が進む', r.played && r.wss[0]?.includes(mHost));
    await done(r);

    // 登録外の#mは使わない（接続自体を試みない）。再生は他の経路で続く
    r = await session('登録外の#m', base + '#m=' + encodeURIComponent('ws://127.0.0.1:18399/x/ws'));
    check('登録外の#m=は接続を試みない', !r.wss.some((u) => u.includes(':18399')));
    check('登録外の#m=は理由を表示して再生は他の経路で進む', r.played && r.via.includes('登録されていない'));
    check('登録外でも確認ダイアログは出ない（登録のみモード）', r.dialogs.length === 0);
    await done(r);

    // 誤パスワードはミラー経由でも検出（暗号文のまま中継されている）
    r = await session('誤パスワード', base, { pw: 'definitely-wrong-password', wrong: true });
    check('ミラー経由でも誤パスワードで「パスワードが違います」', r.wrong && r.wss.some((u) => u.includes(mHost)));
    await done(r);
  } else {
    // 「誰でも」モード: 登録外のミラー(#m=)は確認ダイアログを経て使う
    const hash = '#m=' + encodeURIComponent('ws://' + mHost + '/live-abc_mirror-1/ws');
    let r = await session('登録外・了承', base + hash, { dialog: 'accept' });
    check('登録外ミラーで確認ダイアログが出る（接続先を表示）', r.dialogs.length === 1 && r.dialogs[0].includes(mHost));
    check('了承するとそのミラー経由で再生が進む', r.played && r.via.includes(mHost));
    await done(r);

    r = await session('登録外・拒否', base + hash, { dialog: 'dismiss' });
    check('拒否するとそのミラーへ接続しない', !r.wss.some((u) => u.includes(mHost)));
    check('拒否しても元から再生が進む', r.played && !r.via.includes(mHost));
    await done(r);

    r = await session('指定なし', base);
    check('#m=なしなら元から再生（不通の登録ミラーは使わない順）', r.played && r.dialogs.length === 0);
    await done(r);
  }
} catch (e) {
  console.log('例外: ' + e.message); failed = true;
}
await browser.close();
process.exit(failed ? 1 : 0);
