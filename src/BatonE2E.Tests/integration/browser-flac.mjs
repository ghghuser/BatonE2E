// FLAC配信を実ブラウザ(Chromium)で再生できるか確認する（MSEはFLAC非対応のため、視聴ページのWebAudio経路を使う）。
// 使い方: node browser-flac.mjs <baseUrl> <password>
import { chromium } from 'playwright';

const [base, pw] = process.argv.slice(2);
const browser = await chromium.launch({ headless: true, args: ['--autoplay-policy=no-user-gesture-required'] });
const page = await browser.newPage();
const logs = [];
page.on('console', (m) => logs.push('console: ' + m.text()));
page.on('pageerror', (e) => logs.push('pageerror: ' + e.message));
let failed = false;
async function until(fn, timeoutMs) {
  const end = Date.now() + timeoutMs;
  while (Date.now() < end) { if (await page.evaluate(fn)) return true; await page.waitForTimeout(250); }
  return false;
}
const check = (name, ok) => { console.log(`${ok ? 'OK  ' : 'NG  '}${name}`); if (!ok) failed = true; };
try {
  await page.goto(base);
  await page.fill('#pw', pw);
  await page.click('#go');
  const played = await until(() => typeof FL !== 'undefined' && FL.n >= 3 && FL.ctx && FL.ctx.currentTime > 1.5, 45000);
  const st = await page.evaluate(() => ({ n: FL.n, t: FL.ctx ? FL.ctx.currentTime : -1, status: document.getElementById('status').textContent, err: document.getElementById('err').textContent }));
  check(`FLACをWebAudioで復号して再生（バッチ${st.n}件・再生時刻${st.t.toFixed(2)}秒）`, played);
  check('状態表示が「受信・再生中」', st.status.includes('受信・再生中'));
  check('エラー表示なし', st.err === '');
  await page.click('#go');   // 停止
  await page.waitForTimeout(500);
  check('停止で表示が「停止しました」', (await page.evaluate(() => document.getElementById('status').textContent)).includes('停止しました'));
} catch (e) {
  console.log('例外: ' + e.message); failed = true;
}
if (failed) console.log(logs.join('\n'));
await browser.close();
process.exit(failed ? 1 : 0);
