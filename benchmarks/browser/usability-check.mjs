import { DatabaseSync } from "node:sqlite";
import { viewport } from "./frontend-check.mjs";

const atEnd = "(()=>{const l=document.querySelector('.duel-log');return l.clientHeight>0 && l.scrollHeight-l.clientHeight-l.scrollTop<=2})()";
const through = "Number(document.querySelector('.duel-log').dataset.lastEvent)";
const firstEvent = "Number(document.querySelector('.duel-log li').dataset.event)";
const click = async (ui, selector) => {
    const element = "document.querySelector(" + JSON.stringify(selector) + ")";
    await ui.until(element + " && !" + element + ".matches(':disabled')", selector);
    await ui.ev(element + ".click()");
};

export async function followPublicLog(first, peer) {
    let expected = await first.ev(through);
    async function coin(player = first) {
        await player.click("Coin");
        expected++;
        await first.until(through + "===" + expected, "New coin event");
    }

    for (const position of ["0", "l.scrollHeight/3", "l.scrollHeight"]) {
        await first.ev("(()=>{const l=document.querySelector('.duel-log');l.scrollTop=" + position + "})()");
        await coin();
        await first.until(atEnd, "Log follows from " + position);
    }
    while (expected < 52) await coin();
    const count = await first.ev(through);
    await first.click("Older events");
    await first.until(firstEvent + "<" + (count - 49), "Earlier history window");
    await coin();
    await first.until(firstEvent + "===" + (expected - 49) + " && " + atEnd, "New event returns to the live window");
    await first.shot("log-atualizado");

    await viewport(first, [390,844,true]);
    await click(first, "#battle-activity-toggle");
    await first.until(atEnd, "Opened mobile log follows latest");
    await click(first, "#battle-activity-toggle");
    await coin(peer);
    await click(first, "#battle-activity-toggle");
    await first.until(atEnd, "Reopened mobile log follows latest");
    await first.shot("log-mobile-reaberto");
    await viewport(first, [1366,768]);
    await peer.until(through + "===" + expected, "Same public log through both browsers");
}

export async function catalogEdits(ui, path, dbPath) {
    const db = new DatabaseSync(dbPath);
    try {
        db.exec("BEGIN");
        const add = db.prepare("INSERT INTO Cards(Id,CardId,Name,Type,Description,ImageUrl) VALUES(?,?,?,?,?,?)");
        for (let i=1;i<=83;i++) add.run(crypto.randomUUID().toUpperCase(),801000+i,"Cave Skull "+String(i).padStart(2,"0"),0,"Synthetic","");
        add.run(crypto.randomUUID().toUpperCase(),801101,"Ritual Skull",1,"Synthetic","");
        add.run(crypto.randomUUID().toUpperCase(),801102,"Skull Snare",2,"Synthetic","");
        db.exec("COMMIT");
    } finally { db.close(); }

    const names = "[...document.querySelectorAll('.catalog-card strong')].map(item=>item.textContent.trim())";
    const search = async (term, type, first) => {
        await ui.go(path, "Add Cards");
        await ui.ev("(()=>{const f=document.querySelector('.catalog-search');f.elements.q.value="+
            JSON.stringify(term)+";f.elements.type.value="+JSON.stringify(type)+";f.requestSubmit()})()");
        await ui.until(names+".at(0)==="+JSON.stringify(first),"Search results for " + term + " / " + type);
        return ui.ev(names);
    };
    let firstSet;
    for (const term of ["skull","Skull","SKULL","sk"]) {
        const result = await search(term, "Monster", "Cave Skull 01");
        firstSet ??= result;
        if(JSON.stringify(firstSet)!==JSON.stringify(result)||result.length!==50) throw Error("Name variants differ");
    }
    for (const [type, first] of [["","Browser synthetic item 00001"],["Monster","Browser synthetic item 00003"],
        ["Spell","Browser synthetic item 00001"],["Trap","Browser synthetic item 00002"]]) {
        if((await search("", type, first)).length!==50) throw Error("Empty search did not preserve pagination");
    }
    await search("skull","Monster","Cave Skull 01");
    await ui.click("Next page");
    await ui.until(names+".at(0)==='Cave Skull 51' && new URLSearchParams(location.search).get('page')==='2'","Filtered page two");
    const expected = await ui.ev(names);
    const target = ".catalog-card:last-child button[type=submit]";
    await ui.ev("document.querySelector("+JSON.stringify(target)+").scrollIntoView({block:'center'})");
    const offset = await ui.ev("scrollY");
    if(offset<100) throw Error("Scroll position fixture did not scroll");
    await click(ui,target);
    const composition = ".composition-card:has(a[aria-label*='Cave Skull 83'])";
    const hasCopies = n => ui.until("document.querySelector("+JSON.stringify(composition+" .count")+")?.textContent.includes('× "+n+"')","Composition has " + n + " copies");
    async function verify() {
        const query = await ui.ev("Object.fromEntries(new URLSearchParams(location.search))");
        if(query.q!=="skull"||query.type!=="Monster"||query.page!=="2"||JSON.stringify(await ui.ev(names))!==JSON.stringify(expected))
            throw Error("Filters or results were lost after an edit");
    }
    await hasCopies(1);
    await verify();
    await ui.until("Math.abs(scrollY-"+offset+")<40","Restored document scroll");
    await ui.shot("catalogo-pagina-2");
    await click(ui,composition+" form[action*='/add'] button");
    await hasCopies(2); await verify();
    await click(ui,composition+" form[action*='/remove'] button");
    await hasCopies(1); await verify();
    await click(ui,composition+" form[action*='/remove'] button");
    await ui.until("!document.querySelector("+JSON.stringify(composition)+")","Card removed");
    await verify();
}
