import { addFixtureCards, boardGeometry, language, tap, viewport } from "./frontend-check.mjs";
import { DatabaseSync } from "node:sqlite";

const pause = ms => new Promise(resolve => setTimeout(resolve, ms));
const hand = ".player-bottom .hand-cards .card-btn";
const ownSlot = i => ".player-bottom .monster:nth-child(" + (i + 2) + ")";
const selector = value => "document.querySelector(" + JSON.stringify(value) + ")";
const total = ui => ui.ev("Number(document.querySelector('.duel-log').dataset.lastEvent)");
const count = (ui, target, expected) =>
    ui.until("document.querySelectorAll(" + JSON.stringify(target) + ").length===" + expected, target + " · " + expected);

export async function point(ui, target, scroll = true) {
    const element = selector(target);
    await ui.until(element + "?.getClientRects().length", target);
    if (scroll) await ui.ev(element + ".scrollIntoView({block:'center',inline:'nearest'})");
    const p = await ui.ev("(() => {const e=" + element + ";const r=e.getBoundingClientRect();return {x:r.left+r.width/2,y:r.top+r.height/2};})()");
    if (!await ui.ev(element + ".contains(document.elementFromPoint(" + p.x + "," + p.y + "))"))
        throw Error("Mouse target was not reachable: " + target);
    return p;
}

export async function mouse(ui, target, button = "left") {
    await ui.api("Page.bringToFront", {});
    const p = await point(ui, target);
    await ui.api("Input.dispatchMouseEvent", { type: "mouseMoved", ...p });
    await ui.api("Input.dispatchMouseEvent", { type: "mousePressed", button, clickCount: 1, ...p });
    await ui.api("Input.dispatchMouseEvent", { type: "mouseReleased", button, clickCount: 1, ...p });
}

async function key(ui, name, virtualKey) {
    const code = name === " " ? "Space" : name;
    const text = name === "Enter" ? "\r" : name === " " ? " " : undefined;
    await ui.api("Input.dispatchKeyEvent", { type: "keyDown", key: name, code, text, windowsVirtualKeyCode: virtualKey });
    await ui.api("Input.dispatchKeyEvent", { type: "keyUp", key: name, code, windowsVirtualKeyCode: virtualKey });
}

export async function drag(ui, source, destination, evidence) {
    await ui.api("Page.bringToFront", {});
    const from = await point(ui, source);
    const to = await point(ui, destination, false);
    await ui.api("Input.setInterceptDrags", { enabled: true });
    try {
        const intercepted = ui.nextEvent("Input.dragIntercepted");
        intercepted.catch(() => {});
        await ui.api("Input.dispatchMouseEvent", { type: "mouseMoved", ...from });
        await ui.api("Input.dispatchMouseEvent", { type: "mousePressed", button: "left", buttons: 1, clickCount: 1, ...from });
        await ui.api("Input.dispatchMouseEvent", { type: "mouseMoved", button: "left", buttons: 1, x: from.x + 14, y: from.y });
        const {data} = await intercepted;
        await ui.api("Input.dispatchDragEvent", { type: "dragEnter", ...to, data });
        await ui.api("Input.dispatchDragEvent", { type: "dragOver", ...to, data });
        if (evidence) {
            await ui.until("Boolean(document.querySelector('.duel-dragging .duel-over'))", "Candidate highlighted while dragging");
            await count(ui,destination+" img",0);
            await ui.shot(evidence);
        }
        await ui.api("Input.dispatchDragEvent", { type: "drop", ...to, data });
        await ui.api("Input.dispatchMouseEvent", { type: "mouseReleased", button: "left", clickCount: 1, ...to });
    } finally { await ui.api("Input.setInterceptDrags", { enabled: false }); }
}

export async function hold(ui, target, move = false) {
    await ui.api("Page.bringToFront", {});
    const p = await point(ui, target);
    await ui.api("Input.dispatchTouchEvent", { type: "touchStart", touchPoints: [p] });
    if (move) await ui.api("Input.dispatchTouchEvent", { type: "touchMove", touchPoints: [{x:p.x,y:p.y-28}] });
    await pause(575);
    await ui.api("Input.dispatchTouchEvent", { type: "touchEnd", touchPoints: [] });
}

const menu = "[data-duel-menu]";
const menuFits = "(() => {const menu=document.querySelector('[data-duel-menu]');if(!menu)return false;" +
    "const r=menu.getBoundingClientRect();return r.left>=0 && r.top>=0 && r.right<=innerWidth && r.bottom<=innerHeight;})()";
const log = "document.querySelector('.duel-log').textContent.includes";
const waitsForLog = (ui, text) => ui.until(log+"("+JSON.stringify(text)+")", text);

export async function duelInteractions(a, b, dbPath, login, deck) {
    for (const [ui, name] of [[a,"PointerPlayer"],[b,"TouchPlayer"]]) {
        await login(ui,name,"Synthetic "+crypto.randomUUID(),true);
        await deck(ui);
    }
    addFixtureCards(dbPath, ["PointerPlayer","TouchPlayer"]);
    const db = new DatabaseSync(dbPath);
    try {
        db.exec("UPDATE Cards SET Type=0, Attack=1500, Defense=1100, Level=4 WHERE CardId BETWEEN 500001 AND 500009");
    } finally { db.close(); }
    await a.go("/lobby","Create Battle");
    await a.click("Create Battle"); await a.includes("Deck 1 (11)");
    const battle = await a.ev("location.pathname");
    await b.go("/lobby","Join Battle");
    await b.enter("[name=code]",battle.split("/").pop());
    await b.click("Join Battle"); await b.includes("Deck 1 (11)");
    await a.click("Deck 1 (11)"); await a.click("Ready"); await a.includes("You: Ready");
    await b.click("Deck 1 (11)"); await b.click("Ready");
    await a.includes("Your Hand"); await b.includes("Your Hand");
    await viewport(a,[1920,1080]); await viewport(b,[1366,768]);

    await a.click("Draw 1"); await count(a,hand,1);
    const amount = async (ui, value) => ui.ev("(() => {const input=document.querySelector('.player-bottom .duel-quantity input');" +
        "input.value="+value+";input.dispatchEvent(new Event('change',{bubbles:true}));})()");
    await amount(a,4); await a.click("Draw cards"); await count(a,hand,5);
    await amount(a,11); await a.click("Draw cards"); await a.includes("There are not enough cards in that deck.");
    await count(a,hand,5);
    await amount(b,2); await b.click("Draw cards"); await count(b,hand,2);
    await waitsForLog(a,"draw 4 cards");
    await a.shot("mao");

    const over = await point(a,hand);
    await a.api("Input.dispatchMouseEvent",{type:"mouseMoved",...over});
    await a.until("Boolean(document.querySelector('.duel-card-detail img'))","Hover shows projected card detail");
    await a.shot("previa");
    await mouse(a,hand,"right"); await a.until(menuFits,"Desktop context menu fits");
    await a.shot("menu-desktop");
    await key(a,"Escape",27); await count(a,menu,0);

    await a.ev(selector(hand)+".focus()");
    await a.until("document.activeElement==="+selector(hand),"Focused hand card");
    await key(a," ",32);
    await a.includes("Cancel selection");
    const cancellation = await total(a);
    await a.click("Cancel selection");
    await count(a,"[data-duel-place]",0);
    if (await total(a)!==cancellation) throw Error("Canceling a selection sent an action");

    await drag(a,hand,ownSlot(0),"arraste");
    await a.click("Summon");
    await count(a,ownSlot(0)+" img",1); await count(a,hand,4);
    const unchanged = await total(a);
    await drag(a,hand,ownSlot(0));
    await drag(a,hand,".battle-title h1");
    await pause(180);
    if (await total(a)!==unchanged) throw Error("An occupied or external drop changed the log");
    await count(a,hand,4);
    await drag(a,ownSlot(0)+" button",ownSlot(1));
    await count(a,ownSlot(0)+" img",0); await count(a,ownSlot(1)+" img",1);
    await drag(a,ownSlot(1)+" button",".player-bottom .graveyard button");
    await a.includes("GY (1)");

    await mouse(a,hand);
    await a.until("Boolean(document.querySelector('.duel-card-detail .description'))","Selected card is enlarged with description");
    await a.until("document.querySelector('.duel-card-detail .card-attributes')?.textContent.includes('1500')",
        "Stored attributes appear below the card");
    await a.shot("detalhes");
    await mouse(a,ownSlot(2)+" [data-duel-place]");
    await a.click("Set in defense");
    await count(a,ownSlot(2)+" img",1);
    await b.until("Boolean(document.querySelector('.player-top .monster:nth-child(4) img[alt=\"Face-down card\"]'))","Opponent still sees a card back");
    await count(a,hand,3);

    await a.click("Select multiple");
    await mouse(a,hand); await a.includes("Selected cards · 1");
    await mouse(a,hand); await a.includes("Selected cards · 0");
    await mouse(a,hand);
    await mouse(a,hand+":nth-child(2)");
    await a.includes("Selected cards · 2");
    await a.shot("selecao-multipla");
    await a.click("Move group to graveyard"); await a.includes("GY (3)"); await count(a,hand,1);
    await waitsForLog(a,"move 2 cards");

    await language(b,"pt-BR");
    await mouse(b,".player-top .monster:nth-child(4) .card-btn");
    await b.click("Mover para minha mão");
    await a.includes("requested to move a card");
    await a.click("Decline"); await waitsForLog(a,"Declined a permission request.");
    await mouse(b,".player-top .monster:nth-child(4) .card-btn");
    await b.click("Mover para minha mão");
    await a.click("Approve"); await count(b,hand,3);
    await a.click("Inspect hand (3)");
    await a.click("View all");
    await b.click("Autorizar");
    await count(a,".shared-card-view li",3);
    await count(b,".shared-card-view li",0);
    await mouse(a,".shared-card-view li button");
    await a.until("Boolean(document.querySelector('.duel-card-detail .duel-card-type'))","Authorized view opens catalog detail");
    await a.shot("detalhe-autorizado");
    await b.click("Encerrar visualização");
    await count(a,".duel-card-detail",0);

    const sizes = [[1366,768],[1920,1080],[2560,1440],[768,1024],[1024,768],
        [360,800,true],[390,844,true],[844,390,true]];
    for (const size of sizes) {
        await viewport(a,size);
        const geometry=await boardGeometry(a);
        if(geometry.bad || geometry.overlaps.length || geometry.width!==geometry.scrollWidth)
            throw Error("Field overflow at " + size.slice(0,2).join("x"));
    }
    await viewport(a,[390,844,true]);
    await hold(a,hand,true);
    await count(a,menu,0);
    await hold(a,hand);
    await a.until(menuFits,"Portrait touch menu fits");
    await a.shot("menu-retrato");
    await tap(a,menu+" [data-context-close]");
    await count(a,menu,0);
    await tap(a,hand);
    await tap(a,"#battle-inspector-toggle");
    await a.until("Boolean(document.querySelector('.inspector.rail-open .duel-card-detail img'))","Touch opens enlarged card");
    await a.shot("detalhes-mobile");
    await tap(a,"#battle-inspector .rail-close");
    await tap(a,ownSlot(0)+" [data-duel-place]");
    await tap(a,"[data-placement-menu] button:first-child");
    await count(a,ownSlot(0)+" img",1);

    await viewport(b,[844,390,true]);
    await hold(b,hand);
    await b.until(menuFits,"Landscape touch menu fits");
    await b.shot("menu-paisagem");
    await tap(b,menu+" [data-context-close]");
    await count(b,menu,0);
    await waitsForLog(b,"mover uma carta");
}
