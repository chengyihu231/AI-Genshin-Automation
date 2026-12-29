import test from 'node:test';
import assert from 'node:assert/strict';
import { pathToFileURL } from 'node:url';
const {createCheckpoints} = await import(process.argv[2] ?
  pathToFileURL(process.argv[2]) : '../skills/genshin-dragon/scripts/checkpoints.mjs');
function example() {
  let time=0;
  const at=[];
  const inc=ms => {time+=ms};
  const watch=createCheckpoints({now:()=>time,sleep:async ms=>inc(ms)});
  const read=async()=>{at.push(time);return true};
  return {watch,inc,read,at};
}
const good={mode:'run',ok:true,submitted:1,completed:1,released:true};
const pathView={stage:'稻妻 / 与瑞希会面',scene:'travel',trail:'absent',prompt:true};
test('teleport, stairs, bridge and door: a visible trail wins over a V hint',async()=>{
  const {watch,read}=example();
  for (const metres of [83,66,48,30]) {
    await watch.check(read);
    assert.deepEqual(watch.route({...pathView,trail:'visible'}),{decision:'follow'},String(metres));
    assert.throws(()=>watch.route(pathView));
    watch.finish(watch.begin(),good); // a separate movement, never a tracking ticket
  }
  await watch.check(read);
  assert.deepEqual(watch.route(pathView),{decision:'inspect'});
  await watch.check(read);
  assert.deepEqual(watch.route({...pathView,scene:'interaction'}),{decision:'interaction'});
});
test('one tracking ticket, then a fresh view even after release, no retry on a timer',async()=>{
  const {watch,read,inc}=example();
  assert.throws(()=>watch.route(pathView));
  await watch.check(read);
  const first=watch.route(pathView);
  assert.equal(first.decision,'track');
  assert.throws(()=>watch.begin());
  assert.equal((await watch.check(read,'now')).state,'pending');
  assert.throws(()=>watch.route(pathView));
  watch.finish(first.ticket,good);
  assert.throws(()=>watch.route(pathView));
  inc(33000);
  assert.equal((await watch.check(read)).state,'recheck');
  assert.throws(()=>watch.route(pathView));
  await watch.check(read);
  assert.deepEqual(watch.route({...pathView,stage:' 稻妻  / 与瑞希会面 '}),{decision:'inspect'});
  await watch.check(read);
  const next=watch.route({...pathView,stage:'稻妻 / 听从瑞希的指示'});
  assert.equal(next.decision,'track');
  watch.finish(next.ticket,good);
  await watch.check(read);
  assert.deepEqual(watch.route(pathView),{decision:'inspect'});
});
test('only independent journal evidence can rearm the same stage on a later view',async()=>{
  const {watch,read}=example();
  await watch.check(read);
  assert.deepEqual(watch.route({...pathView,scene:'journal-on'}),{decision:'recheck'});
  await watch.check(read);
  assert.deepEqual(watch.route(pathView),{decision:'inspect'});
  await watch.check(read);
  assert.deepEqual(watch.route({...pathView,scene:'journal-off'}),{decision:'recheck'});
  assert.throws(()=>watch.route(pathView));
  await watch.check(read);
  assert.equal(watch.route(pathView).decision,'track');
});
test('unclear ground, other prompts, danger and lack of progress never issue a V ticket',async()=>{
  for (const [patch,decision] of [
    [{trail:'unclear'},'inspect'],[{trail:undefined},'inspect'],[{prompt:false},'inspect'],
    [{prompt:'true'},'inspect'],[{prompt:undefined},'inspect'],[{stage:'  '},'verify-quest'],
    [{stage:'去旅馆 31米'},'verify-quest'],[{stage:'Visit the inn (29 m)'},'verify-quest'],
    [{scene:'clock'},'clock'],[{scene:'search'},'search'],[{scene:'interaction'},'interaction'],
    [{scene:'blocked'},'recheck'],[{scene:'loading'},'recheck'],[{scene:undefined},'recheck'],
    [{stalled:2,trail:'visible'},'verify-quest'],[{stalled:3},'verify-quest']
  ]) {
    const {watch,read}=example();
    await watch.check(read);
    assert.deepEqual(watch.route({...pathView,...patch}),{decision});
  }
});
test('expired view, lost focus and unconfirmed V all fail closed',async()=>{
  const {watch,read,inc}=example();
  await watch.check(read);
  inc(10000);
  assert.throws(()=>watch.route(pathView));
  await watch.check(read);
  const {ticket}=watch.route(pathView);
  assert.throws(()=>watch.finish(ticket,{...good,released:false}));
  assert.equal((await watch.check(read)).state,'stopped');
  assert.throws(()=>watch.route(pathView));
  const other=example();
  assert.equal((await other.watch.check(async()=>false)).state,'stopped');
  assert.throws(()=>other.watch.route(pathView));
});
function combat(count) {
  return {...good, submitted:count, completed:count, released:count===0 ? null : true,
    vision:{shadow:false,reason:'time_limit',decisions:count}};
}
test('combat permits zero through eight verified taps and always requires a new frame',async()=>{
  const {watch,read,inc,at}=example();
  assert.throws(()=>watch.beginCombat());
  for(const count of [0,1,8]) {
    assert.equal((await watch.check(read)).state,'review');
    assert.throws(()=>watch.begin(null));
    assert.throws(()=>watch.beginCombat(count));
    const ticket=watch.beginCombat();
    assert.throws(()=>watch.beginCombat());
    assert.throws(()=>watch.begin());
    inc(4000);
    assert.equal(watch.finish(ticket,JSON.stringify(combat(count))),'recheck');
    assert.throws(()=>watch.beginCombat());
    assert.throws(()=>watch.begin());
  }
  await watch.check(read);
  assert.deepEqual(at,[0,4000,8000,10000,14000]);
});
test('combat rejects mismatched receipts and never rearms after an error',async()=>{
  const valid=combat(1);
  for(const receipt of [
    null,'timeout',good,combat(-1),combat(1.1),combat(9),combat('1'),
    {...combat(0),released:true},{...combat(0),released:undefined},
    {...valid,released:null},{...valid,completed:0},{...valid,ok:false},
    {...valid,mode:'watch'},{...valid,mode:'preview'},{...valid,stop_unconfirmed:true},
    ...[{shadow:true},{shadow:undefined},{reason:' '},{reason:0},{decisions:2}]
      .map(patch=>({...valid,vision:{...valid.vision,...patch}}))
  ]) {
    const {watch,read}=example();
    await watch.check(read);
    const id=watch.beginCombat();
    assert.throws(()=>watch.finish(id,receipt));
    assert.equal((await watch.check(read)).state,'stopped');
    assert.throws(()=>watch.beginCombat());
  }
});
test('fixed count tickets do not accept combat receipts even at the same count',async()=>{
  const {watch,read}=example();
  await watch.check(read);
  const id=watch.begin(1);
  assert.throws(()=>watch.finish(id,combat(1)));
  assert.equal((await watch.check(read)).state,'stopped');
});
test('fixed schedule across scenes, early read, late read and multiple missed ticks',async()=>{
  const {watch,inc,read,at}=example();
  await watch.check(read);
  inc(3300); await watch.check(read,'now');
  await watch.check(read); await watch.check(read);
  inc(11000);assert.equal((await watch.check(read)).lateMs,1000);
  await watch.check(read);
  inc(36000);
  assert.equal((await watch.check(read)).state,'recheck');
  inc(100);
  await watch.check(read);
  await watch.check(read);
  assert.deepEqual(at,[0,3300,10000,20000,31000,40000,76000,76100,80000]);
});
test('an action spans a deadline, recheck after receipt, no second action on stale view',async()=>{
  const {watch,inc,read,at}=example();
  await watch.check(read);
  const id=watch.begin();
  assert.equal((await watch.check(read)).state,'pending');
  assert.throws(()=>watch.begin());
  inc(500);watch.finish(id,good);
  assert.throws(()=>watch.begin());
  assert.equal((await watch.check(read)).state,'review');
  await watch.check(read);
  assert.deepEqual(at,[0,10000,10500,20000]);
});
test('receipt arriving mid-capture does not validate that frame',async()=>{
  const {watch,read}=example();
  await watch.check(read);
  const id=watch.begin();
  assert.equal((await watch.check(async()=>{watch.finish(id,good);return true})).state,'recheck');
  assert.throws(()=>watch.begin());
  assert.equal((await watch.check(read)).state,'review');
});
test('slow capture and stale decision require recheck',async()=>{
  const {watch,inc,read}=example();
  assert.equal((await watch.check(async()=>{inc(12200);return true})).state,'recheck');
  assert.throws(()=>watch.begin());
  assert.equal((await watch.check(read)).nextMs,7800);
  inc(7801);assert.throws(()=>watch.begin());
});
test('unknown, unconfirmed and mismatched receipts stop the session',async()=>{
  for (const patch of [{ok:false},{released:false},{completed:0},{mode:'plan'},{submitted:2},{stop_unconfirmed:true},null]) {
    const {watch,read}=example();
    await watch.check(read);
    const id=watch.begin();
    assert.throws(()=>watch.finish(id,patch&&{...good,...patch}));
    assert.equal((await watch.check(read)).state,'stopped');
  }
});
test('handoff and loss of read access stop future checks',async()=>{
  const {watch,read,at}=example();
  await watch.check(read);
  const id=watch.begin();watch.stop();
  assert.equal(watch.finish(id,good),'stopped');
  assert.equal((await watch.check(read)).state,'stopped');
  assert.deepEqual(at,[0]);
  const b=example();
  assert.equal((await b.watch.check(async()=>false)).state,'stopped');
  assert.throws(()=>b.watch.begin());
});
test('only one outstanding read, no delivery after stop',async()=>{
  const {watch}=example();
  let done;
  const pending=watch.check(()=>new Promise(resolve=>{done=resolve}));
  await assert.rejects(watch.check(async()=>true));
  watch.stop();done(true);
  assert.equal((await pending).state,'stopped');
});
test('read exceptions stop the session',async()=>{
  const {watch,read}=example();
  await assert.rejects(watch.check(async()=>{throw Error('No window')}));
  assert.equal((await watch.check(read)).state,'stopped');
});

test('near-deadline release reads immediately and again on the original tick',async()=>{
  const {watch,read,at,inc}=example();
  await watch.check(read);
  const id=watch.begin();
  inc(9680);
  watch.finish(id,good);
  const frame=await watch.check(read);
  assert.equal(frame.state,'review');
  assert.equal(frame.nextMs,10000);
  assert.equal(frame.refreshed,true);
  assert.deepEqual(at,[0,9680,10000]);
  inc(3000);
  assert.doesNotThrow(()=>watch.begin());
});
test('a second slow frame cannot cause an unbounded read loop',async()=>{
  const {watch,read,at,inc}=example();
  await watch.check(read);
  inc(9990);
  const frame=await watch.check(async()=>{await read(); if(at.length===3)inc(9900); return true},'now');
  assert.deepEqual(at,[0,9990,10000]);
  assert.equal(frame.state,'recheck');
  assert.throws(()=>watch.begin());
  await watch.check(read);
  assert.equal(at.at(-1),20000);
});
test('overdue by 36.7s counts three missed ticks and requires a second view',async()=>{
  const {watch,read,at,inc}=example();
  await watch.check(read);
  inc(46700);
  const frame=await watch.check(read);
  assert.equal(frame.lateMs,36700);
  assert.equal(frame.skippedTicks,3);
  assert.equal(frame.nextMs,3300);
  assert.equal(frame.state,'recheck');
  assert.throws(()=>watch.begin());
  assert.throws(()=>watch.beginCombat());
  inc(100);
  assert.equal((await watch.check(read)).state,'review');
  await watch.check(read);
  assert.deepEqual(at,[0,46700,46800,50000]);
});
test('one full missed period blocks both ticket types, even on an early read',async()=>{
  for (const mode of ['now','tick']) {
    for (const late of [10000, 44534, 57181]) {
      const {watch,read,inc,at}=example();
      await watch.check(read);
      inc(10000+late);
      const stale=await watch.check(read,mode);
      assert.equal(stale.skippedTicks,Math.floor(late/10000));
      assert.equal(stale.state,'recheck');
      assert.equal(stale.refreshed,false);
      assert.throws(()=>watch.begin());
      assert.throws(()=>watch.beginCombat());
      inc(50);
      const current=await watch.check(read);
      assert.equal(current.state,'review');
      assert.equal(at[2],10050+late);
      assert.equal(current.skippedTicks,0);
      assert.equal(current.refreshed,late===57181);
      assert.equal((at.at(-1)+current.nextMs)%10000,0);
      const id=watch.begin();
      watch.finish(id,good);
    }
  }
});
test('normal late check below one missed period retains its near-deadline refresh',async()=>{
  const {watch,read,inc,at}=example();
  await watch.check(read);
  inc(19999);
  const result=await watch.check(read);
  assert.equal(result.state,'review');
  assert.equal(result.skippedTicks,0);
  assert.equal(result.refreshed,true);
  assert.deepEqual(at,[0,19999,20000]);
});
test('another long delay between reads cannot clear the gap',async()=>{
  const {watch,read,inc}=example();
  await watch.check(read);
  for(const delay of [40000,31000]) {
    inc(delay);
    assert.equal((await watch.check(read)).state,'recheck');
    assert.throws(()=>watch.begin());
  }
  assert.equal((await watch.check(async()=>false)).state,'stopped');
  assert.throws(()=>watch.begin());
});
test('overdue pending action stays blocked and only its receipt allows a new view',async()=>{
  const {watch,read,inc}=example();
  await watch.check(read);
  const id=watch.begin();
  inc(41000);
  const pending=await watch.check(read);
  assert.equal(pending.state,'pending');
  assert.equal(pending.skippedTicks,3);
  assert.throws(()=>watch.begin());
  watch.finish(id,good);
  assert.throws(()=>watch.begin());
  assert.equal((await watch.check(read)).state,'review');
});
test('an overdue tick during a refresh cannot return a usable frame',async()=>{
  let time=0;
  const watch=createCheckpoints({now:()=>time,sleep:async ms=>{time+=ms+20000}});
  const read=async()=>true;
  await watch.check(read);
  time=9900;
  const result=await watch.check(read,'now');
  assert.equal(result.skippedTicks,2);
  assert.equal(result.refreshed,true);
  assert.equal(result.state,'recheck');
  assert.throws(()=>watch.beginCombat());
  watch.stop();
  assert.equal((await watch.check(read)).state,'stopped');
});
test('observe-only decision discards the reviewed frame without resetting the clock',async()=>{
  const {watch,read,inc,at}=example();
  await watch.check(read);
  inc(700);
  watch.observeOnly();
  assert.throws(()=>watch.begin());
  assert.throws(()=>watch.beginCombat());
  await watch.check(read);
  assert.deepEqual(at,[0,10000]);
  const id=watch.begin();
  assert.throws(()=>watch.observeOnly());
  watch.finish(id,good);
  assert.throws(()=>watch.begin());
  await watch.check(read);
  watch.stop();
  assert.throws(()=>watch.observeOnly());
});
for (const event of ['finish','stop','bad receipt']) {
  test(event+' wakes a sleeping observer without a delayed read',async()=>{
    let time=0, wake, reads=0;
    const watch=createCheckpoints({now:()=>time,sleep:()=>new Promise(r=>{wake=r})});
    const read=async()=>{reads++;return true};
    await watch.check(read);
    const id=watch.begin();
    const waiting=watch.check(read);
    time=500;
    if(event==='finish') watch.finish(id,good);
    if(event==='stop') watch.stop();
    if(event==='bad receipt') assert.throws(()=>watch.finish(id,'invalid'));
    const result=await Promise.race([waiting,new Promise(r=>setImmediate(()=>r('still waiting')))]);
    assert.notEqual(result,'still waiting');
    assert.equal(result.state,event==='finish'?'review':'stopped');
    if(event==='finish') assert.equal(result.nextMs,9500);
    time=10000;
    wake();
    await new Promise(r=>setImmediate(r));
    assert.equal(reads,event==='finish'?2:1);
  });
}
test('raw controller output must be one complete matching receipt',async()=>{
  for(const raw of [JSON.stringify(good), '', 'timeout', '{}', JSON.stringify(good)+'{}']) {
    const {watch,read}=example();
    await watch.check(read);
    const id=watch.begin();
    if(raw===JSON.stringify(good)){
      assert.equal(watch.finish(id,raw),'recheck');
      assert.throws(()=>watch.begin());
    }else {
      assert.throws(()=>watch.finish(id,raw));
      assert.equal((await watch.check(read)).state,'stopped');
    }
  }
});
test('loss of view on the refresh blocks input even if first frame looked safe',async()=>{
  const {watch,inc,read}=example();
  await watch.check(read);
  inc(9800);
  let frames=0;
  assert.equal((await watch.check(async()=>++frames===1,'now')).state,'stopped');
  assert.throws(()=>watch.begin());
});
test('production timer is interrupted by a real release notification', {timeout:1500},async()=>{
  const watch=createCheckpoints();
  const read=async()=>true;
  await watch.check(read);
  const ticket=watch.begin(3);
  const frame=watch.check(read);
  setTimeout(()=>watch.finish(ticket,{...good,submitted:3,completed:3}),15);
  const result=await frame;
  assert.equal(result.state,'review');
  assert.ok(result.nextMs>8000);
  watch.stop();
});
test('simulated investigation, dialogue, transition and new objective share one clock',async()=>{
  const {watch,read,at,inc}=example();
  await watch.check(read);
  for(const [count,elapsed] of [[1,4400],[1,5250],[6,7200],[1,4100]]){
    const ticket=watch.begin(count);
    inc(elapsed);
    watch.finish(ticket,{...good,submitted:count,completed:count});
    assert.equal((await watch.check(read)).state,'review');
  }
  // No input at the transition. Observe the next objective on the original grid.
  await watch.check(read);
  watch.stop();
  assert.throws(()=>watch.begin());
  assert.deepEqual(at,[0,4400,9650,10000,17200,20000,24100,30000]);
});
