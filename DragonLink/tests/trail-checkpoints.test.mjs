import test from 'node:test';
import assert from 'node:assert/strict';
import {pathToFileURL} from 'node:url';
const {createCheckpoints}=await import(process.argv[2] ?
  pathToFileURL(process.argv[2]) : '../../skills/genshin-dragon/scripts/checkpoints.mjs');
const read=async()=>true;
test('story handoff never shares a combat or fixed-count ticket',async()=>{
  const r={ok:true,mode:'run',submitted:1,completed:1,released:true,
    vision:{model:'story-cnn-v1',reason:'complex',shadow:false,decisions:1,dialogues:0,replies:1,handoff:true}};
  const w=createCheckpoints();
  await w.check(read);
  assert.equal(w.finish(w.beginStory(),r),'handoff');
  assert.throws(()=>w.beginStory());
  await w.check(read);
  const zero={...r,submitted:0,completed:0,released:null,vision:{...r.vision,decisions:0,replies:0}};
  assert.equal(w.finish(w.beginStory(),zero),'handoff');
  for (const name of ['begin','beginCombat','beginStory']){
    const watch=createCheckpoints();
    await watch.check(read);
    assert.throws(()=>watch.finish(watch[name](),name==='beginStory'?{...r,vision:{...r.vision,model:'hud-trail-cnn-v1'}}:r));
  }
});
const receipt={ok:true, mode:'route',submitted:0,completed:0,released:null,
  vision:{model:'hud-trail-cnn-v1',shadow:true,frames:3,elapsed_ms:138,max_frame_ms:21,
    trail:'visible',reason:'stable_chain',support:6,dots:6,candidates:7,
    direction:'right',reference:'1600x900',x:1088,y:550}};
const step={stage:'Inazuma / Meet',scene:'travel',trail:'absent',prompt:true};
const empty={...receipt, vision:{...receipt.vision,trail:'absent',reason:'no_marks',
  support:0,dots:0,candidates:0,direction:null,x:null,y:null}};
test('model positive retains V guard after manual disagreement and a turn',async()=>{
  const w=createCheckpoints();
  await w.check(read);
  assert.deepEqual(w.route({...step,observation:receipt}),{decision:'inspect',direction:'right'});
  await w.check(read,'now');
  assert.deepEqual(w.route({...step,observation:empty}),{decision:'inspect'});
  await w.check(read,'now');
  assert.deepEqual(w.route({...step,trail:'visible',observation:receipt}),{decision:'follow',direction:'right'});
});
test('no model-only V or repeated V, fresh prompt and reviewed ground required',async()=>{
  const w=createCheckpoints();
  for (const patch of [{trail:'unclear'},{trail:'visible',stage:'other'},{prompt:false}]) {
    await w.check(read,'now');
    assert.equal(w.route({...step,...patch,observation:empty}).ticket,undefined);
  }
  await w.check(read,'now');
  const tap=w.route({...step,observation:empty});
  assert.equal(tap.decision,'track');
  w.finish(tap.ticket,{mode:'run',ok:true,submitted:1,completed:1,released:true});
  await w.check(read,'now');
  assert.deepEqual(w.route({...step,observation:empty}),{decision:'inspect'});
});
test('uncertain frames, bad receipts, and non-travel scenes cannot grant a tap',async()=>{
  for(const patch of [null,{}, {ok:false},{mode:'watch'}, {submitted:1}, {released:true},
    ...[{trail:'unclear'},{reason:'frozen'},{max_frame_ms:121},{frames:2},
        {direction:'left',support:7,dots:7,x:333,y:490},{candidates:1},{x:800},{dots:3},
        {elapsed_ms:441},{shadow:false},{model:'other'}].map(x=>({vision:{...empty.vision,...x}}))]) {
    const w=createCheckpoints();
    await w.check(read);
    const obs=patch==null?null:Object.keys(patch).length===0?{}:{...empty,...patch};
    assert.equal(w.route({...step,observation:obs}).ticket,undefined);
  }
  for(const scene of ['clock','interaction','search','blocked']) {
    const w=createCheckpoints();
    await w.check(read);
    assert.equal(w.route({...step,scene,observation:empty}).ticket,undefined);
  }
});
