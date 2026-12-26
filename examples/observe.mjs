// Simulated screen states and receipts. No capture, serial connection or input.
// 以下画面和回执均为模拟数据，脚本不读屏、不连板、不发键。
import { createCheckpoints } from '../skills/genshin-dragon/scripts/checkpoints.mjs';

let ms = 0;
const watch = createCheckpoints({now: () => ms, sleep: async delay => {ms += delay}});
const view = async () => {
  const label = ms < 5000 ? 'Reply / 回复选项' :
    ms < 10000 ? 'Loading / 转场' : 'New objective / 新目标';
  console.log(ms, label);
  return true;
};
const first = await watch.check(view);
if (first.state !== 'review') throw Error('Missing initial frame');
const id = watch.begin(1);
ms = 9600;
watch.finish(id, {ok:true, mode:'run', submitted:1, completed:1, released:true});
const next = await watch.check(view);
console.log(next); // refreshed=true, latest observation at t=10000
// A long interruption could have hidden a change of control or scene.
// 整个周期漏检后，先比对新画面。轨道上的自动行驶只看，不追加前进。
ms = 64534;
const rail = async () => {console.log(ms, 'Auto-travel / 自动行驶'); return true};
const afterGap = await watch.check(rail);
console.log(afterGap); // 44534 ms late, 4 missed periods, recheck
if (afterGap.state !== 'recheck') throw Error('Gap did not invalidate review');
ms += 150;
const confirmed = await watch.check(rail);
if (confirmed.state !== 'review') throw Error('Expected a fresh observation');
watch.observeOnly();
console.log(await watch.check(view)); // next regular read at 70000
watch.stop();
