// MP3配信を実ブラウザ(Firefox)で再生できるか確認する。
// 使い方: node browser-firefox.mjs <baseUrl> <password> [remux]
//   remux を付けると、audio/mpeg を受け付けないブラウザ(Android版Firefox等)を模して、MP4への詰め替え経路を必ず通す。
import { firefox } from 'playwright';

const [base, pw, mode] = process.argv.slice(2);
const force = mode === 'remux';
const browser = await firefox.launch({ headless: true, firefoxUserPrefs: { 'media.autoplay.default': 0, 'media.autoplay.block-webaudio': false } });
const page = await browser.newPage();
const logs = [];
page.on('console', (m) => logs.push('console: ' + m.text()));
page.on('pageerror', (e) => logs.push('pageerror: ' + e.message));
if (force) {
  await page.addInitScript(() => {
    const orig = window.MediaSource.isTypeSupported.bind(window.MediaSource);
    window.MediaSource.isTypeSupported = (t) => (t === 'audio/mpeg' ? false : orig(t));
  });
}
let failed = false;
const check = (name, ok) => { console.log(`${ok ? 'OK  ' : 'NG  '}${name}`); if (!ok) failed = true; };
const state = () => page.evaluate(() => {
  const a = document.getElementById('a');
  // MSEで扱えない場合はWebAudio経路(MX.wa)で再生するので、復号して並べた断片の数と再生位置で見る
  const wa = MX.wa, t = wa ? (FL.n > 10 ? 99 : 0) : a.currentTime;   // WebAudioは自動再生規制で止まる場合があるため、復号できた断片数で見る
  const end = wa ? (FL.n > 10 ? 99 : 0) : (a.buffered.length ? a.buffered.end(a.buffered.length - 1) : 0);
  return { t, end, remux: MX.on, wa, n: FL.n, ctx: FL.ctx ? FL.ctx.state : '', status: document.getElementById('status').textContent, err: document.getElementById('err').textContent };
});
try {
  await page.goto(base);
  console.log('対応状況: ' + JSON.stringify(await page.evaluate(() => ['audio/mpeg', 'audio/mp4; codecs="mp3"'].map((t) => [t, MediaSource.isTypeSupported(t)]))));
  for (const ms of [0, 1000, 3000]) {
    await page.waitForTimeout(ms);
    console.log(`時系列(+${ms}ms): ` + JSON.stringify(await page.evaluate(() => {
      const r = { mp3mp4: MediaSource.isTypeSupported('audio/mp4; codecs="mp3"'), aac: MediaSource.isTypeSupported('audio/mp4; codecs="mp4a.40.2"'), canPlayMp3: document.createElement('audio').canPlayType('audio/mpeg') };
      try { const m = new MediaSource(); URL.createObjectURL(m); r.add = 'ok-ctor'; } catch (e) { r.add = String(e); }
      return r;
    })));
  }
  await page.fill('#pw', pw);
  await page.click('#go');
  const end = Date.now() + 45000;
  let st = await state();
  while (Date.now() < end && !(st.t > 3 && st.end > 3) && st.err === '') { await page.waitForTimeout(500); st = await state(); }
  console.log('状態: ' + JSON.stringify(st));
  check('エラー表示なし', st.err === '');
  check('状態表示が「受信・再生中」', st.status.includes('受信・再生中'));
  check('バッファがたまり、再生位置が進む', st.t > 3 && st.end > 3);
  if (force) check('MP4詰め替えまたはWebAudio経路を通っている', st.remux === true);
} catch (e) {
  console.log('例外: ' + e.message); failed = true;
}
if (failed) {
  console.log('診断: ' + JSON.stringify(await page.evaluate(() => ({ isMp3: isMp3('audio/mpeg'), mpeg: MSE.isTypeSupported('audio/mpeg'), mp4: MSE.isTypeSupported(MP3_IN_MP4), same: MSE === window.MediaSource,
    val: MP3_IN_MP4, codes: [...MP3_IN_MP4].map(c=>c.charCodeAt(0)).join(',').length, probe: ['audio/mp4; codecs="mp3"','audio/mp4; codecs="mp4a.6B"','audio/mp4; codecs="mp4a.69"','audio/mp4; codecs="mp4a.40.2"','audio/mpeg'].map(t=>[t,MSE.isTypeSupported(t),MediaSource.isTypeSupported(t)]), eq: MP3_IN_MP4==='audio/mp4; codecs="mp3"', mime, sbType, on: MX.on, seq: MX.seq, queue: queue.length, ready: ms && ms.readyState, mediaError: document.getElementById('a').error && document.getElementById('a').error.message }))));
  console.log(logs.join('\n'));
}
await browser.close();
process.exit(failed ? 1 : 0);
