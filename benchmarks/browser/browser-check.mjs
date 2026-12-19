import fs from "node:fs/promises";
const [tmp,out]=process.argv.slice(2);
const base=process.env.YGO_BROWSER_BASE, delay=ms=>new Promise(r=>setTimeout(r,ms));
const browserInfo=await (await fetch(process.env.YGO_BROWSER_DEBUG+"/json/version")).json();
const ws=new WebSocket(browserInfo.webSocketDebuggerUrl);
await new Promise((ok,bad)=>{ws.onopen=ok;ws.onerror=bad;});
let seq=0;
const pend=new Map(), checks=[], faults=[], transports=[], frameCounters=new Map();
const browserMetrics={startedUtc:new Date().toISOString(), viewport:[1366,900], browser:"Edge headless", browserVersion:browserInfo.Browser};
const browserStart=performance.now();
ws.onmessage=({data})=>{const m=JSON.parse(data), t=pend.get(m.id); const f=frameCounters.get(m.sessionId); if(f&&m.method==="Network.webSocketFrameReceived"){const d=m.params.response; f.frames++;f.bytes+=d.opcode===2?Buffer.from(d.payloadData,"base64").length:Buffer.byteLength(d.payloadData);} if(m.method==="Network.webSocketCreated") transports.push(new URL(m.params.url).pathname); if(m.method==="Runtime.exceptionThrown" || m.method==="Runtime.consoleAPICalled" && m.params.type==="error" || m.method==="Log.entryAdded" && m.params.entry.level==="error") faults.push({method:m.method,source:m.params?.entry?.source??"runtime",path:m.params?.entry?.url?.replace(/^https?:\/\/[^/]+/,"").split("?")[0]??null});if(t){pend.delete(m.id);m.error?t.bad(Error(m.error.message)):t.ok(m.result);}};
function send(method,params={},sessionId){
  return new Promise((ok,bad)=>{const id=++seq;pend.set(id,{ok,bad});ws.send(JSON.stringify({id,method,params,sessionId}));setTimeout(()=>{if(pend.delete(id))bad(Error("CDP "+method));},12000).unref();});
}
async function check(id,fn){
  try{await fn();checks.push({id,result:"ok"});}catch(e){checks.push({id,result:"falhou",detail:String(e.message).split("\n")[0]});}
  await fs.writeFile(tmp+"/smoke.json",JSON.stringify(checks,null,2));
}
async function browser(width,height,existing,origin=base){
  const browserContextId=existing??(await send("Target.createBrowserContext")).browserContextId;
  const {targetId}=await send("Target.createTarget",{url:"about:blank",browserContextId});
  const {sessionId}=await send("Target.attachToTarget",{targetId,flatten:true});
  const api=(m,p)=>send(m,p,sessionId);
  for(const domain of ["Page","Runtime","DOM","Network","Log","Performance"]) await api(domain+".enable",{});
  await api("Network.setBlockedURLs",{urls:["https://*"]});
  await api("Emulation.setDeviceMetricsOverride",{width,height,deviceScaleFactor:1,mobile:width<600});
  async function ev(expression){const r=await api("Runtime.evaluate",{expression,returnByValue:true,awaitPromise:true});if(r.exceptionDetails)throw Error("expressão CDP falhou");return r.result.value;}
  async function until(exp,label){for(let k=0;k<80;k++){try{const v=await ev(exp);if(v)return v;}catch{}await delay(150);}throw Error("Espera excedida: "+label);}
  const includes=x=>until("document.body?.innerText.includes("+JSON.stringify(x)+")",x);
  async function go(path,x){const r=await api("Page.navigate",{url:origin+path});if(r.errorText)throw Error(r.errorText);await includes(x);}
  async function enter(selector,value){const ref="document.querySelector("+JSON.stringify(selector)+")";await until(ref+" != null",selector);await ev(ref+".value="+JSON.stringify(value));}
  async function click(x){const ref="[...document.querySelectorAll('button'),...document.querySelectorAll('a')].find(e=>e.textContent.trim()==="+JSON.stringify(x)+" && !e.disabled)";await until("Boolean("+ref+")",x);await ev(ref+".click()");}
  async function shot(name){await delay(250);const r=await api("Page.captureScreenshot",{format:"png",fromSurface:true});await fs.writeFile(out+"/screenshots/"+name+".png",Buffer.from(r.data,"base64"));}
  const frameCounter={frames:0,bytes:0};frameCounters.set(sessionId,frameCounter);
  const performanceMetrics=async()=>Object.fromEntries((await api("Performance.getMetrics",{})).metrics.filter(m=>["TaskDuration","ScriptDuration","LayoutDuration","JSHeapUsedSize","Nodes"].includes(m.name)).map(m=>[m.name,m.value]));
  return {api,ev,until,includes,go,enter,click,shot,browserContextId,traffic:()=>({...frameCounter}),performance:performanceMetrics};
}

const a=await browser(1366,900,undefined,process.env.YGO_BROWSER_A), b=await browser(1366,900,undefined,process.env.YGO_BROWSER_B), c=await browser(1366,900), mobile=await browser(390,844);
const operator=JSON.parse(await fs.readFile(tmp+"/browser-operator.json","utf8"));
const fixturePrefix=JSON.stringify({data:[{id:9900101,name:"Synthetic Test Card",type:"Normal Monster",desc:"Synthetic audit text.",atk:100,def:0,level:1,card_images:[{id:9900101,image_url:"data:image/gif;base64,R0lGODlhAQABAIAAAAAAAP///yH5BAEAAAAALAAAAAABAAEAAAIBRAA7"}]}]} ); await fs.writeFile(tmp+"/NewCards.json",JSON.stringify({data:Array(2).fill(JSON.parse(fixturePrefix).data[0])}));
const includesIn=(ui,selector,x)=>ui.until("document.querySelector("+JSON.stringify(selector)+")?.innerText.includes("+JSON.stringify(x)+")",x);
const clickIn=async(ui,selector)=>{const ref="document.querySelector("+JSON.stringify(selector)+")";await ui.until(ref+" && !"+ref+".disabled",selector);await ui.ev(ref+".click()");};
const count=(ui,selector,n)=>ui.until("document.querySelectorAll("+JSON.stringify(selector)+").length==="+n,selector+" = "+n);
const checkField=(ui,value)=>ui.until("document.querySelector('input[type=checkbox][disabled]')===null && document.querySelector('label.duel-panel input')?.checked==="+value,"Permission checkbox");
const setPermission=async(ui,value)=>{await clickIn(ui,"label.duel-panel input");await checkField(ui,value);};
const waitRoles=async(ui)=>{await ui.includes("Your Hand");await ui.includes("Opponent Hand");};
let battle="";
async function login(ui,who,pass,register){
  await ui.go("/login","Register");
  if(register){
    await ui.enter("[name=nickname]",who);await ui.enter("[name=password]",pass);await ui.click("Register");
    await ui.includes("Registration request completed");
  }
  await ui.enter("[name=nickname]",who);await ui.enter("[name=password]",pass);await ui.click("Login");
  await ui.includes("Create Battle");await ui.includes("User: "+who);
}
async function deck(ui){
  await ui.go("/decks","Create new deck");await ui.click("Create new deck");await ui.includes("No cards in this deck yet.");
  await ui.enter("[name=q]","Synthetic Test Card");await ui.click("Search");await ui.includes("Search Results");
  await ui.click("View Details");await ui.includes("Synthetic audit text.");await ui.click("Close");await ui.includes("Search Results");
  await ui.click("Add");await ui.includes("× 1");await ui.click("+ copy");await ui.includes("× 2");
  await ui.click("+ copy");await ui.includes("× 3");await ui.click("- remove");await ui.includes("× 2");
  await ui.click("+ copy");await ui.includes("× 3");
}
await check("home_and_login",async()=>{await a.go("/","Welcome");await login(a,operator.nickname,operator.password,false);});
await check("catalog_operator_import",async()=>{
  await a.go("/import-cards","Waiting for file...");await delay(600);
  const {root}=await a.api("DOM.getDocument",{depth:1});
  const {nodeId}=await a.api("DOM.querySelector",{nodeId:root.nodeId,selector:"input[type=file]"});
  await a.api("DOM.setFileInputFiles",{nodeId,files:[tmp+"/NewCards.json"]});
  await a.includes("Selected file");await a.click("Import");await a.includes("Import complete. Added 1 new cards, skipped 1.");await a.click("Import");await a.includes("Import complete. Added 0 new cards, skipped 2.");
});
await check("decks_and_second_account",async()=>{
  await deck(a);
  await login(b,"DuelGuest","Synthetic browser "+crypto.randomUUID(),true);
  await b.go("/import-cards","This page is unavailable to this account.");
  await deck(b);
});
await check("catalog_volume_and_result_navigation",async()=>{
  await a.go("/decks","Open");await a.click("Open");await a.includes("Add Cards");
  await a.enter("[name=q]","Browser synthetic item");
  const start=performance.now();
  await a.click("Search");await a.includes("Search Results");
  const countResults="[...document.querySelectorAll('form button')].filter(e=>e.textContent.trim()==='Add').length";
  await a.until("document.readyState==='complete'&&("+countResults+"===50||"+countResults+"===1000)","Large catalog rendered");
  const latencyMs=performance.now()-start;
  const measure=()=>a.ev(countResults);
  const rows=await measure();
  const next=await a.ev("[...document.querySelectorAll('a,button')].some(e=>e.textContent.trim()==='Next page')");
  if(rows!==1000&&rows!==50)throw Error("Unexpected catalogue result count: "+rows);
  if(next){
    await a.click("Next page"); await a.includes("Browser synthetic item 00051");
    await a.until(countResults+"===50","Second catalogue page rendered");
    await clickIn(a,"form:has(input[name=details]):has(input[name=q]) button");
    await includesIn(a,"dialog","Browser synthetic item 00051");
    await includesIn(a,"dialog","Synthetic large fixture");
    await a.click("Close");
    await a.includes("Browser synthetic item 00051");
    await count(a,"dialog",0);
    await a.click("Previous page");
    await a.includes("Browser synthetic item 00001");
  }
  browserMetrics.catalog={fixtureCards:1000,firstRenderRows:rows,latencyMs,pagination:next};
});

await check("deck_rename_and_reload",async()=>{
  const path=await b.ev("location.pathname");
  await b.enter("[name=name]","Synthetic renamed deck");
  await b.click("Save Name");await b.includes("Deck: Synthetic renamed deck");
  await b.go(path,"Deck: Synthetic renamed deck");
});
await check("room_setup_and_start",async()=>{
  await a.go("/lobby","Create Battle");await a.click("Create Battle");await a.includes("Deck 1 (3)");
  battle=await a.ev("location.pathname");
  await b.go("/lobby","Join Battle");await b.enter("[name=code]",battle.split("/").pop());await b.click("Join Battle");await b.includes("Synthetic renamed deck (3)");
  await a.click("Deck 1 (3)"); await a.click("Ready"); await a.includes("You: Ready");
  await b.click("Synthetic renamed deck (3)"); await b.click("Ready"); await waitRoles(a);await waitRoles(b);
  await checkField(a,false);await checkField(b,false);
});
await check("outsider_rejected",async()=>{
  if(!battle)throw Error("No started battle");
  await login(c,"DuelObserver","Synthetic browser "+crypto.randomUUID(),true);
  await c.go(battle,"Battle is unavailable to this account.");
  await count(c,".board",0);
  await c.go("/lobby","Join Battle");await c.enter("[name=code]",battle.split("/").pop());await c.click("Join Battle");
  await c.includes("Battle is unavailable or full.");
});

await check("permissions_decline_cancel_and_approve",async()=>{
  await b.click("Draw 1");await a.includes("Inspect hand (1)");await a.click("Inspect hand (1)");
  await a.click("View all");await b.includes("requested to view 1 card(s)");
  await b.click("Decline");await a.includes("Declined");
  await a.click("View all");await a.click("Cancel request");await b.includes("Canceled");
  await a.click("View all");await b.click("Approve");await count(a,".shared-card-view li",1);await count(b,".shared-card-view li",0);
  await b.click("End view");await count(a,".shared-card-view",0);
});
await check("general_permission_and_temporary_deck",async()=>{
  await setPermission(b,true);await checkField(a,false);
  await a.click("View all");await count(a,".shared-card-view li",1);
  await a.click("End view");await count(b,".shared-card-view",0);
  await setPermission(b,false);
  await a.click("View all");await includesIn(a,".permission-request:last-child","Pending").catch(async()=>await a.includes("Waiting for the opponent's permission."));
  await a.click("Cancel request");await a.click("Close zone");
  await clickIn(a,".player-top .deck button");
  await count(a,"section[aria-label='Zone cards'] input[type=checkbox]",2);
  await a.ev("document.querySelectorAll('section[aria-label=\"Zone cards\"] input[type=checkbox]').forEach(e=>e.click())");
  await a.click("View selected");await b.click("Approve");await count(a,".shared-card-view li",2);
  await a.click("End view");await count(b,".shared-card-view",0);
  await a.click("Close zone");
});
await check("duel_actions_and_public_log",async()=>{
  await count(a,".player-top input[type=number]",0);
  await a.ev("const f=document.querySelector('[aria-label=\"Life point change\"]'); f.value='-100'; f.dispatchEvent(new Event('change',{bubbles:true}));");
  await a.click("Apply");await includesIn(b,".player-top","7900");
  await a.click("Coin");await a.until("/Coin: (Heads|Tails)/.test(document.body.innerText)","Coin result");
  await b.click("Dice");await a.until("/Dice: [1-6]/.test(document.body.innerText)","Dice synchronized");
  await a.click("Shuffle");await includesIn(a,".duel-log","shuffle DuelOperator");await a.click("Draw 1");await count(a,".player-bottom .hand button",1);
  await clickIn(a,".player-bottom .hand button");await a.includes("Confirm & choose slot");
  await a.click("Confirm & choose slot");await clickIn(a,".player-bottom .slot.monster button");
  await count(a,".player-bottom .slot.monster img",1);await clickIn(a,".player-bottom .slot.monster button");
  await a.click("Send to Graveyard");await a.includes("GY (1)");
  const logs=await a.ev("document.querySelector('.duel-log').textContent.replace(/\\s+/g,' ').trim()");
  await b.until("document.querySelector('.duel-log').textContent.replace(/\\s+/g,' ').trim()==="+JSON.stringify(logs),"Same public log");
  if(logs.includes("Synthetic Test Card"))throw Error("Private identity in log");
  await a.shot("duel-final");
});
await check("field_states_transfer_and_empty_deck",async()=>{
  let phase="gravéyard-to-hand"; try { const detail='section[aria-label="Card details"]';
  const flag=async (ui,title)=>{
    const ref="[...document.querySelectorAll('section[aria-label=\"Card details\"] label')].find(l=>l.textContent.trim()==="+JSON.stringify(title)+")?.querySelector('input')";
    await ui.until("Boolean("+ref+")",title);
    await ui.ev(ref+".click()");
  };
  await clickIn(a,".player-bottom .graveyard button");
  await a.click("Synthetic Test Card");
  await a.click("Move to my hand");
  await count(a,".player-bottom .hand button",1);
  await a.click("Close zone");
  await clickIn(a,".player-bottom .hand button");
  await a.click("Toggle reveal");
  await b.click("Inspect hand (1)");
  await includesIn(b,"section[aria-label='Zone cards']","Synthetic Test Card");
  await b.click("Close zone");
  await clickIn(a,".player-bottom .hand button");
  await a.includes("Confirm & choose slot");
  phase="place face down"; await flag(a,"Place face down");
  phase="place in defense"; await flag(a,"Place in defense");
  await a.click("Confirm & choose slot");
  await clickIn(a,".player-bottom .slot.monster button");
  const ownField=".player-bottom .slot.monster button";
  const enemyField=".player-top .slot.monster img";
  await count(b,enemyField+".defense[alt='Face-down card']",1);
  phase="modify field state"; await clickIn(a,ownField);
  await a.click("Switch position");
  await count(b,enemyField+":not(.defense)[alt='Face-down card']",1);
  phase="modify field state"; await clickIn(a,ownField);
  await a.click("Flip face");
  await count(b,enemyField+"[alt='Synthetic Test Card']",1);
  phase="modify field state"; await clickIn(a,ownField);
  await a.click("Flip face");
  await count(b,enemyField+"[alt='Face-down card']",1);
  phase="modify field state"; await clickIn(a,ownField);
  phase="authorized transfer"; await a.click("Move to opponent hand");
  await b.includes("requested to move a card");
  await count(a,ownField,1);
  await count(b,".player-bottom .hand button",1);
  await b.click("Approve");
  await count(a,ownField,0);
  await count(b,".player-bottom .hand button",2);
  await a.includes("Inspect hand (2)");

  phase="return to deck"; await clickIn(b,".player-bottom .hand button"); await b.until("Boolean(document.querySelector("+JSON.stringify(detail+" select")+"))","Return position selector");
  await b.ev("const select=document.querySelector("+JSON.stringify(detail+" select")+"); select.value='Bottom'; select.dispatchEvent(new Event('change',{bubbles:true}));");
  await b.click("Return to my deck");
  await count(b,".player-bottom .hand button",1);
  await includesIn(b,".player-bottom .deck","Deck (3)");
  phase="draw and empty stack"; await a.click("Draw 1");await count(a,".player-bottom .hand button",1);
  await a.click("Draw 1");await count(a,".player-bottom .hand button",2);
  await a.click("Draw 1");
  await a.includes("That deck is empty.");
  await count(a,".player-bottom .hand button",2);
  phase="shuffle empty and compare logs"; const older=await a.ev("document.querySelector(\".duel-log\").textContent"); await a.click("Shuffle"); await a.until("document.querySelector(\".duel-log\").textContent!=="+JSON.stringify(older),"New shuffle log");
  const history=await a.ev("document.querySelector('.duel-log').textContent.replace(/\\s+/g,' ').trim()");
  await b.until("document.querySelector('.duel-log').textContent.replace(/\\s+/g,' ').trim()==="+JSON.stringify(history),"Equal post-transfer log");
  if(history.includes("Synthetic Test Card"))throw Error("Identidade privada no log");
} catch(error) { throw Error(phase+" "+error.message); }
});
await check("long_public_history_and_navigation",async()=>{
  const countThrough=ui=>ui.ev("Number(document.querySelector('.duel-log')?.dataset.lastEvent||document.querySelectorAll('.duel-log li').length)");
  const initial=await countThrough(a);
  const previous={a:a.traffic(),b:b.traffic()};
  const counters=await Promise.all([a.performance(),b.performance()]);
  const start=performance.now(), delays=[];
  for(let i=1;i<=120;i++){
    const begin=performance.now();
    await a.click("Coin");
    let seen=false;
    for(let n=0;n<300;n++){
      if(await countThrough(a)>=initial+i){seen=true;break;}
      await delay(8);
    }
    if(!seen)throw Error("New coin roll missing from the local log");
    delays.push(performance.now()-begin);
  }
  await b.until("Number(document.querySelector('.duel-log')?.dataset.lastEvent||document.querySelectorAll('.duel-log li').length)>="+(initial+120),"Peer caught up");
  const durationMs=performance.now()-start;
  const after={a:a.traffic(),b:b.traffic()};
  const finalCounters=await Promise.all([a.performance(),b.performance()]);
  const rendered=await a.ev("document.querySelectorAll('.duel-log li').length");
  const total=await countThrough(a);
  if(total!==initial+120)throw Error("Duplicate or missing public history");
  if(rendered<total){
    await a.click("Older events");
    await a.until("document.querySelector('.duel-log li[data-event]')?.dataset.event!=='"+(total-rendered+1)+"'","Earlier event page");
    await a.click("Latest");
    await a.until("Number(document.querySelector('.duel-log li:last-child')?.dataset.event)==="+total,"Return to latest event");
  }
  delays.sort((x,y)=>x-y);
  browserMetrics.history={actions:120,total,rendered,durationMs,actionToRenderMs:{
      median:(delays[59]+delays[60])/2,p95:delays[113],p99:delays[118],min:delays[0],max:delays.at(-1)},
    circuitPayloadBytes:(after.a.bytes-previous.a.bytes)+(after.b.bytes-previous.b.bytes),
    circuitFrames:(after.a.frames-previous.a.frames)+(after.b.frames-previous.b.frames),
    performanceBefore:counters,performanceAfter:finalCounters};
});

const wire=async (party,op="status")=>{
  const response=await fetch(process.env.YGO_BROWSER_NET+"/"+party+"/"+op);
  if(!response.ok)throw Error("Proxy de teste indisponível");
  return response.json();
};
const connected=ui=>ui.until("document.querySelector('.duel-presence')?.textContent.trim()==='Connected'","Duel connection synchronized");
const publicLog=ui=>ui.ev("document.querySelector('.duel-log')?.textContent.replace(/\\s+/g,' ').trim()");
const waitWire=async (party,count)=>{
  for(let i=0;i<75;i++){const state=await wire(party);if(state.upgrades>count&&state.active>0)return;await delay(100);}
  throw Error("O WebSocket do circuito não voltou");
};
await check("reload_one_and_both_restore_current_board",async()=>{
  const original=await publicLog(a);
  const first=await wire("a");
  const oneStart=performance.now();
  await a.api("Page.reload",{});
  await waitWire("a",first.upgrades);
  await connected(a);
  await includesIn(a,".player-bottom .player-info","7900");
  if(await publicLog(a)!==original)throw Error("Histórico divergente após atualizar A");
  const oneReloadMs=performance.now()-oneStart;
  const before=await Promise.all([wire("a"),wire("b")]);
  const bothStart=performance.now();
  await Promise.all([a.api("Page.reload",{}),b.api("Page.reload",{})]);
  await Promise.all([waitWire("a",before[0].upgrades),waitWire("b",before[1].upgrades)]);
  await Promise.all([connected(a),connected(b)]);
  await count(a,".player-bottom .hand button",2);
  if(await publicLog(a)!==original || await publicLog(b)!==original)throw Error("Histórico divergente após atualizar ambos");
  browserMetrics.reload={oneReloadMs,bothReloadMs:performance.now()-bothStart};
});
await check("abrupt_browser_socket_loss_and_resume",async()=>{
  await setPermission(b,true);
  await clickIn(a,".player-top .deck button");
  await a.click("View all");
  await count(a,".shared-card-view li",3);
  const prior=await wire("b");
  if(prior.active<1)throw Error("O navegador de B não estava conectado via WebSocket");
  const down=await wire("b","off");
  if(down.closed<=prior.closed)throw Error("Nenhum WebSocket foi interrompido");
  await a.until("/Reconnecting|Disconnected/.test(document.querySelector('.player-top .player-info')?.innerText??'')","Opponent lost connection");
  await count(a,".shared-card-view",0);
  await a.click("Close zone");
  await a.ev("const lifeOnBreak=document.querySelector('[aria-label=\"Life point change\"]'); lifeOnBreak.value='-75'; lifeOnBreak.dispatchEvent(new Event('change',{bubbles:true}));");
  await a.click("Apply");
  await includesIn(a,".player-bottom .player-info","7825");
  const recoveryStart=performance.now();
  await wire("b","on");
  await waitWire("b",prior.upgrades);
  await connected(b);
  await includesIn(b,".player-top .player-info","7825");
  await count(b,".shared-card-view",0);
  browserMetrics.socketRecoveryMs=performance.now()-recoveryStart;
  await checkField(b,false);
  await clickIn(a,".player-top .deck button");
  await a.click("View all");
  await b.includes("requested to view");
  await a.click("Cancel request");
  await a.click("Close zone");
  await b.click("Coin");
  await includesIn(a,".duel-log","Coin:");
});
await check("second_tab_replaces_the_previous_connection",async()=>{
  const second=await browser(1366,900,a.browserContextId,process.env.YGO_BROWSER_A);
  await second.go(battle,"Your Hand");
  await connected(second);
  await a.includes("This battle connection was replaced by another tab or browser.");
  await a.until("document.querySelector('.duel-controls')?.disabled===true","Superseded controls disabled");
  await count(a,".shared-card-view",0);
  await second.click("Dice");
  await second.includes("Action completed.");
  await a.go(battle+"?return=1","Your Hand");
  await connected(a);
  await second.includes("This battle connection was replaced by another tab or browser.");
  await includesIn(a,".player-bottom .player-info","7825");
  await second.api("Page.navigate",{url:"about:blank"});
});

await check("rejoin_log_and_finalization",async()=>{
  if(!battle)throw Error("No started battle");
  await a.go(battle,"Your Hand");await a.includes("Duel log");
  if(await a.ev("document.querySelector(\".duel-log\").textContent.includes(\"8000 to 7900\")")){} else { await a.click("Older events"); await a.click("Older events"); await includesIn(a,".duel-log","8000 to 7900"); await a.click("Latest"); }
  await count(a,".shared-card-view",0);
  await a.click("End duel");await a.click("Confirm end duel");
  await b.includes("The duel has ended.");await includesIn(b,".duel-log","Ended the duel.");
});
await check("logout_revokes_access",async()=>{
  await b.go("/login","Logout");await b.click("Logout");
  await b.until("!Array.from(document.querySelectorAll('button')).some(e=>e.textContent.trim()==='Logout')","Logout complete");
  await b.go(battle,"Login");
  await count(b,".board",0);
});
await check("ended_battle_expires_without_connected_players",async()=>{
  await a.go("/lobby","Create Battle");
  const {DatabaseSync}=await import("node:sqlite");
  const db=new DatabaseSync(tmp+"/browser.sqlite",{readOnly:true});
  try{
    const current=db.prepare("SELECT RuntimeStatus AS state FROM Matches WHERE Code=?");
    const code=battle.split("/").pop();
    let expired=false;
    for(let i=0;i<115;i++){if(current.get(code)?.state===4){expired=true;break;}await delay(180);}
    if(!expired)throw Error("O runtime terminou, mas a sala não expirou no prazo");
  }finally{db.close();}
  await a.go(battle,"This battle expired while both players were disconnected.");
  await count(a,".board",0);
});

await check("mobile_login",async()=>{await mobile.go("/login","Register");await mobile.shot("login-mobile");});
browserMetrics.durationMs=performance.now()-browserStart;
browserMetrics.scenarios=checks.map(({id,result})=>({id,result}));
await fs.writeFile(tmp+"/browser-metrics.json",JSON.stringify(browserMetrics,null,2));
await fs.writeFile(tmp+"/browser-transports.json",JSON.stringify(transports,null,2));
await fs.writeFile(tmp+"/browser-console.json",JSON.stringify(faults,null,2));
await send("Browser.close").catch(()=>{});
