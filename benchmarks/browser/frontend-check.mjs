import { DatabaseSync } from "node:sqlite";

const pause = (ms) => new Promise(resolve => setTimeout(resolve, ms));
const sizes = [
    [1366, 768], [1920, 1080], [2560, 1440], [768, 1024],
    [1024, 768], [360, 800, true], [390, 844, true], [844, 390, true]
];

export async function viewport(ui, [width, height, mobile = false]) {
    await ui.api("Emulation.setDeviceMetricsOverride", {
        width, height, mobile, deviceScaleFactor: 1,
        screenOrientation: { type: width > height ? "landscapePrimary" : "portraitPrimary", angle: width > height ? 90 : 0 }
    });
    await ui.api("Emulation.setTouchEmulationEnabled", { enabled: mobile });
}

const query = selector => "document.querySelector(" + JSON.stringify(selector) + ")";

async function inputPoint(ui, element, label) {
    await ui.api("Page.bringToFront", {});
    for (let attempt = 0; attempt < 25; attempt++) {
        await ui.ev("(" + element + ")?.scrollIntoView({block:'center',inline:'nearest'})");
        await pause(65);
        const point = await ui.ev("(() => { const e=" + element + "; if(!e || e.matches(':disabled')) return null;" +
            " const r=e.getBoundingClientRect(), x=(Math.max(0,r.left)+Math.min(innerWidth,r.right))/2," +
            " y=(Math.max(0,r.top)+Math.min(innerHeight,r.bottom))/2;" +
            " return e.contains(document.elementFromPoint(x,y)) ? {x,y} : null; })()");
        if (point) return point;
    }
    throw Error("Target could not be reached: " + label);
}

export async function tap(ui, selector) {
    await touchAt(ui, await inputPoint(ui, query(selector), selector));
}

async function touchAt(ui, point) {
    await ui.api("Input.dispatchTouchEvent", { type: "touchStart", touchPoints: [point] });
    await ui.api("Input.dispatchTouchEvent", { type: "touchEnd", touchPoints: [] });
}

async function mouse(ui, selector) {
    const point = await inputPoint(ui, query(selector), selector);
    await ui.api("Input.dispatchMouseEvent", { type: "mousePressed", button: "left", clickCount: 1, ...point });
    await ui.api("Input.dispatchMouseEvent", { type: "mouseReleased", button: "left", clickCount: 1, ...point });
}

async function key(ui, name, code, modifiers = 0) {
    await ui.api("Input.dispatchKeyEvent", { type: "rawKeyDown", key: name, code: name, windowsVirtualKeyCode: code, modifiers });
    await ui.api("Input.dispatchKeyEvent", { type: "keyUp", key: name, code: name, windowsVirtualKeyCode: code, modifiers });
}

async function action(ui, label) {
    const expression = "[...document.querySelectorAll('button')].find(e=>e.textContent.trim()===" +
        JSON.stringify(label) + " && !e.matches(':disabled') && e.getClientRects().length)";
    await touchAt(ui, await inputPoint(ui, expression, label));
}

export async function language(ui, value) {
    const script = "(() => {const picker=document.querySelector('.language-control select');if(!picker)return;picker.value=" +
        JSON.stringify(value) + ";picker.dispatchEvent(new Event('change',{bubbles:true}));})()";
    for (let attempt = 0; attempt < 50; attempt++) {
        await ui.ev(script);
        if (await ui.ev("document.documentElement.lang") === value) return;
        await pause(90);
    }
    throw Error("Language did not change: " + value);
}

async function resetScroll(ui) {
    await ui.ev("window.scrollTo(0,0)");
}

const match = (ui, selector, value) => ui.until(
    "document.querySelector(" + JSON.stringify(selector) + ")?.textContent.includes(" + JSON.stringify(value) + ")",
    selector + " · " + value);

export async function catalogRegression(ui, editorPath) {
    await ui.go(editorPath + "?q=Browser+synthetic+item", "Browser synthetic item 00001");
    const layout = [];
    for (const size of [sizes[0], sizes[6]]) {
        await viewport(ui, size);
        layout.push(await ui.ev("({viewport:innerWidth,height:document.documentElement.scrollHeight," +
            "lazy:document.querySelectorAll('.catalog-card img[loading=lazy]').length," +
            "images:document.querySelectorAll('.catalog-card img').length})"));
    }
    await viewport(ui, sizes[0]);
    await mouse(ui, ".pagination a[href*='page=2']");
    await match(ui, ".catalog-card", "00051");
    await ui.until("new URL(location.href).searchParams.get('page')==='2'","Page two URL");

    const trigger = ".catalog-card [data-card-detail]";
    const source = await ui.ev("document.querySelector(" + JSON.stringify(trigger) + ").id");
    await mouse(ui, trigger);
    await ui.until("document.querySelector('dialog')?.matches(':modal')", "Modal in top layer");
    await ui.until("document.activeElement.hasAttribute('data-close-detail')", "Initial focus on close");
    for (const modifiers of [0, 0, 8]) {
        await key(ui, "Tab", 9, modifiers);
        if (!await ui.ev("document.querySelector('dialog').contains(document.activeElement)"))
            throw Error("Focus escaped card details");
    }

    for (const size of [sizes[0], sizes[6], sizes[7]]) {
        await viewport(ui, size);
        const fits = await ui.ev("(() => {const d=document.querySelector('dialog'),r=d.getBoundingClientRect(),c=d.querySelector('button').getBoundingClientRect(); return r.left>=0 && r.top>=0 && r.right<=innerWidth && r.bottom<=innerHeight && c.bottom<=innerHeight;})()");
        if (!fits) throw Error("Dialog extends past viewport: " + size.slice(0, 2).join("x"));
        await ui.shot("detail-en-" + size.slice(0, 2).join("x"));
    }
    await viewport(ui, sizes[0]);
    await key(ui, "Escape", 27);
    await ui.until("!document.querySelector('dialog') && !new URL(location.href).searchParams.has('details')", "Escape closed modal");
    await ui.until("document.activeElement.id===" + JSON.stringify(source), "Focus returned to catalog card");
    await match(ui, ".catalog-card", "00051");
    await mouse(ui, trigger);
    await ui.until("document.querySelector('dialog')?.matches(':modal')", "Modal reopened");
    await ui.api("Input.dispatchMouseEvent", { type: "mousePressed", x: 5, y: 35, button: "left", clickCount: 1 });
    await ui.api("Input.dispatchMouseEvent", { type: "mouseReleased", x: 5, y: 35, button: "left", clickCount: 1 });
    await ui.until("!document.querySelector('dialog')", "Backdrop closed modal");

    await mouse(ui, ".pagination a:not([href*='page=3'])");
    await match(ui, ".catalog-card", "00001");
    await ui.ev("history.back()");
    await match(ui, ".catalog-card", "00051");
    await ui.ev("history.forward()");
    await match(ui, ".catalog-card", "00001");
    await ui.api("Page.reload", {});
    await match(ui, ".catalog-card", "00001");
    await ui.enter("[name=type]", "Spell");
    await ui.click("Search");
    await ui.until("new URL(location.href).searchParams.get('type')==='Spell' && document.querySelector('#catalog-type')?.value==='Spell'", "Filter synchronized");
    await ui.until("[...document.querySelectorAll('.catalog-card strong')].length===50 && [...document.querySelectorAll('.catalog-card strong')].every(e=>Number(e.textContent.slice(-5))%3===1)", "Only spells on first page");
    await ui.enter("[name=q]", "Browser synthetic item 00004");
    await ui.click("Search");
    await ui.until("document.querySelectorAll('.catalog-card').length===1 && document.querySelector('.catalog-card strong').textContent.endsWith('00004') && new URL(location.href).searchParams.get('q')==='Browser synthetic item 00004'", "New search synchronized");
    return layout;
}

export async function localizedPages(ui, editorPath) {
    await ui.go("/", "Unrestricted");
    await ui.shot("home-en");
    await language(ui, "pt-BR");
    await ui.includes("mesa de duelo privada");
    await ui.shot("home-pt");
    await ui.go("/login", "Apelido");
    if (!await ui.ev("document.documentElement.lang==='pt-BR' && document.querySelector('.language-control select').value==='pt-BR'"))
        throw Error("Locale lost after navigation");
    await ui.shot("login-pt");
    await ui.ev("document.querySelector('[name=nickname]').focus()");
    await key(ui, "Tab", 9);
    await ui.until("document.activeElement.id==='password'", "Password follows nickname by keyboard");
    await ui.click("Cadastrar");
    await ui.until("document.querySelector('[name=nickname]')?.validationMessage==='Informe seu apelido.'", "Localized native validation");
    await ui.go("/lobby", "Criar sala");
    await ui.shot("lobby-pt");
    await ui.go("/decks", "Seus decks");
    await ui.shot("decks-pt");
    await ui.go("/import-cards", "Importar cartas");
    await ui.shot("import-pt");
    await ui.go(editorPath + "?q=Browser+synthetic+item", "Resultados da busca");
    await ui.shot("editor-pt");
    await ui.click("Ver detalhes");
    await ui.until("document.querySelector('dialog')?.matches(':modal')", "Localized modal shown");
    await match(ui, "dialog", "Synthetic large fixture");
    await ui.shot("detail-pt");
    await ui.click("Fechar");
    await ui.until("!document.querySelector('dialog')", "Portuguese modal closed");
    await ui.api("Page.reload", {});
    await match(ui, "h1", "Editor de deck");
    await language(ui, "en");
    await match(ui, "h1", "Deck Builder");
    await ui.shot("editor-en");
}

export function addFixtureCards(dbPath, nicknames) {
    const db = new DatabaseSync(dbPath);
    try {
        db.exec("PRAGMA foreign_keys=ON; BEGIN IMMEDIATE");
        const cards = db.prepare("SELECT Id FROM Cards WHERE CardId BETWEEN 500001 AND 500008 ORDER BY CardId").all();
        const deck = db.prepare("SELECT d.Id FROM Decks d JOIN Users u ON u.Id=d.UserId WHERE u.Nickname=?");
        const add = db.prepare('INSERT INTO DeckCards(Id,DeckId,CardId,"Count",Position) VALUES(?,?,?,1,0)');
        for (const nickname of nicknames) {
            const id = deck.get(nickname)?.Id;
            if (cards.length !== 8 || !id) throw Error("Missing synthetic deck contents");
            for (const card of cards) add.run(crypto.randomUUID().toUpperCase(), id, card.Id);
        }
        db.exec("COMMIT");
    } finally { db.close(); }
}

export async function boardGeometry(ui) {
    return ui.ev("(() => {const rows=[...document.querySelectorAll('.row')], root=document.documentElement;" +
        " const rect=e=>{const r=e.getBoundingClientRect();return [r.left,r.top,r.right,r.bottom].map(x=>Math.round(x*100)/100);};" +
        " const slots=rows.flatMap(row=>[...row.children].map(rect));" +
        " const bad=slots.filter(r=>r[0]<-1 || r[2]>root.clientWidth+1 || r[2]-r[0]<24 || r[3]-r[1]<24).length;" +
        " const overlaps=[...document.querySelectorAll('.slot-img.defense')].flatMap(img=>{const a=rect(img),b=rect(img.closest('.slot,.field-magic'));return a[0]<b[0]-1 || a[2]>b[2]+1 || a[1]<b[1]-1 || a[3]>b[3]+1 ? [{image:a,slot:b}] : [];});" +
        " return {width:root.clientWidth,scrollWidth:root.scrollWidth,slots,bad,overlaps, height:root.scrollHeight};})()");
}

export async function mobileDuel({ first, second, dbPath, login, deck, results }) {
    const names = ["PortraitDuel", "LandscapeDuel"];
    await viewport(first, sizes[6]);
    await viewport(second, sizes[7]);
    for (const [index, ui] of [first, second].entries()) {
        try {
            await login(ui, names[index], "Synthetic " + crypto.randomUUID(), true);
            await deck(ui);
        } catch (error) {
            throw Error("Mobile setup " + (index + 1) + ": " + error.message);
        }
    }
    addFixtureCards(dbPath, names);

    await first.go("/lobby", "Create Battle");
    await action(first, "Create Battle");
    await first.includes("Deck 1 (11)");
    const path = await first.ev("location.pathname");
    await first.shot("prepare-en");
    await language(first, "pt-BR");
    await first.includes("Escolha seu deck");
    await first.shot("prepare-pt");
    await language(first, "en");
    await second.go("/lobby", "Join Battle");
    await second.until("document.readyState==='complete'","Lobby loaded");
    await language(second, "pt-BR");
    await language(second, "en");
    await tap(second, "[name=code]");
    await second.api("Input.insertText", { text: path.split("/").pop() });
    await second.until("document.querySelector('[name=code]').value===" + JSON.stringify(path.split("/").pop()), "Battle code entered by touch");
    await action(second, "Join Battle");
    try { await second.includes("Deck 1 (11)"); }
    catch (error) {
        await second.shot("mobile-join-diagnostic");
        throw Error(error.message+" after mobile join at "+await second.ev("location.pathname+location.search"));
    }
    await action(first, "Deck 1 (11)");
    await action(first, "Ready");
    await first.includes("You: Ready");
    await action(second, "Deck 1 (11)");
    await action(second, "Ready");
    await match(first, ".hand h3", "Your Hand");
    await match(second, ".hand h3", "Your Hand");
    await first.shot("board-empty-portrait");
    await second.shot("board-empty-landscape");

    const hand = ".player-bottom .hand .card-btn";
    const inspectHandCard = async ui => {
        const selected = query(hand) + "?.getAttribute('aria-pressed')==='true'";
        if (!await ui.ev(selected)) {
            await tap(ui, hand);
            await ui.until(selected, "Hand card selected");
        }
        if (!await ui.ev("Boolean(document.querySelector('#battle-inspector.rail-open'))"))
            await tap(ui, "#battle-inspector-toggle");
        await ui.until("Boolean(document.querySelector('#battle-inspector.rail-open'))", "Card details panel opened");
    };
    const handCount = (ui, n) => ui.until("document.querySelectorAll(" + JSON.stringify(hand) + ").length===" + n, "Hand size " + n);
    const place = async (ui, zone, slot, defense = false, hidden = false) => {
        await inspectHandCard(ui);
        await match(ui, "#battle-inspector", "Place on my field");
        await action(ui, "Place on my field");
        const row = zone === "field"
            ? ".player-bottom .field-magic"
            : ".player-bottom .row:has(." + zone + ") > ." + zone + ":nth-child(" + (slot + 2) + ")";
        await tap(ui, row + " [data-duel-place]");
        if (zone === "monster") await action(ui, defense || hidden ? "Set in defense" : "Summon");
        if (zone === "spelltrap") await action(ui, hidden ? "Set face down" : "Activate");
        if (zone === "monster" && defense && !hidden) {
            await tap(ui, row + " .card-btn");
            await tap(ui, "#battle-inspector-toggle");
            await action(ui, "Flip face");
            await action(ui, "Close");
        }
        await ui.until("Boolean(document.querySelector(" + JSON.stringify(row + " .slot-img") + "))","Placed card " + zone + " " + slot);
    };

    for (const ui of [first, second]) {
        for (let n = 1; n <= 6; n++) {
            await action(ui, "Draw 1");
            await handCount(ui, n);
        }
    }
    await place(first, "monster", 0, true);
    await place(first, "spelltrap", 2, false, true);
    await place(first, "field", 0);
    await inspectHandCard(first);
    await action(first, "Send to Graveyard");
    await match(first, ".player-bottom .graveyard", "GY (1)");
    await place(second, "monster", 0, true, true);
    await place(second, "monster", 1);
    await place(second, "monster", 2);
    await place(second, "spelltrap", 0, false, true);
    await first.until("document.querySelectorAll('.player-top .monster .slot-img').length===3","Opponent field synchronized");

    const snapshot = [];
    for (const size of sizes) {
        await viewport(first, size);
        await resetScroll(first);
        const geometry = await boardGeometry(first);
        if (geometry.bad || geometry.overlaps.length || geometry.width !== geometry.scrollWidth)
            throw Error("Overflow or overlapping cards at " + size.slice(0,2).join("x") + " " + JSON.stringify({ ...geometry, slots: undefined }));
        snapshot.push({ viewport: size.slice(0, 2), ...geometry, slots: undefined });
        await first.shot("board-" + size.slice(0,2).join("x"));
    }
    results.board = snapshot;

    await viewport(first, sizes[0]);
    await mouse(first, hand);
    await match(first, "#battle-inspector", "Place on my field");
    await first.shot("board-card-details-en");

    await viewport(first, [683, 384]);
    const reflow = await boardGeometry(first);
    if (reflow.bad || reflow.width !== reflow.scrollWidth) throw Error("Field overflow at 200% equivalent reflow");
    await viewport(first, sizes[6]);
    await first.api("Emulation.setPageScaleFactor", { pageScaleFactor: 2 });
    await first.until("visualViewport.scale===2", "Pinch zoom at 200%");
    results.zoom = { reflowWidth: reflow.width, scaledVisualWidth: await first.ev("visualViewport.width") };
    await first.api("Emulation.setPageScaleFactor", { pageScaleFactor: 1 });
    if (await first.ev("Boolean(document.querySelector('#battle-inspector.rail-open'))")) await action(first, "Close");

    await viewport(first, sizes[6]);
    await resetScroll(first);
    const before = await boardGeometry(first);
    await inspectHandCard(first);
    await language(first, "pt-BR");
    await match(first, "#battle-inspector", "Colocar no meu campo");
    await first.shot("board-card-details-pt");
    await language(first, "en");
    await action(first, "Place on my field");
    const after = await boardGeometry(first);
    if (after.bad || after.overlaps.length || after.width !== after.scrollWidth ||
        JSON.stringify(before.slots.map(r=>[r[0],r[2],r[3]-r[1]])) !== JSON.stringify(after.slots.map(r=>[r[0],r[2],r[3]-r[1]])))
        throw Error("Slot selection moved or clipped the field");
    await first.shot("choose-slot-portrait");
    await tap(first, ".player-bottom .monster [data-duel-place]");
    await action(first, "Summon");
    await first.until("document.querySelectorAll('.player-bottom .monster .slot-img').length===2","Additional slot placed");

    await action(first, "Coin");
    await match(first, ".center-results", "Coin:");
    await action(second, "Dice");
    await first.until("/Dice: [1-6]/.test(document.querySelector('.center-results').textContent)", "Dice synchronized");

    await tap(first, ".opponent-hand > button");
    await action(first, "View all");
    await match(second, "#battle-activity-toggle .count", "1");
    const event = await second.ev("document.querySelector('.duel-log').dataset.lastEvent");
    await language(second, "pt-BR");
    await match(second, "#battle-activity-toggle .count", "1");
    if (await second.ev("document.querySelector('.duel-log').dataset.lastEvent") !== event)
        throw Error("Language switch changed the duel log");
    await tap(second, "#battle-activity-toggle");
    await second.shot("permission-pt-landscape");
    await action(second, "Autorizar");
    await first.until("document.querySelectorAll('.shared-card-view li').length===2", "Authorized cards visible to requester");
    if (await second.ev("document.querySelectorAll('.shared-card-view li').length") !== 0)
        throw Error("Shared private details appeared on the recipient projection");
    await first.ev("document.querySelector('#battle-inspector .rail-close').click()");
    await tap(first, "#battle-activity-toggle");
    await first.shot("temporary-view-en-portrait");
    await second.shot("temporary-view-pt-landscape");
    await action(second, "Encerrar visualização");
    await first.until("document.querySelectorAll('.shared-card-view').length===0","Temporary view revoked");
    await first.shot("log-en-portrait");
    await action(first, "Close");
    await action(first, "End duel");
    await first.shot("confirm-end-portrait");
    await action(first, "Confirm end duel");
    await first.includes("The duel has ended.");
    await second.includes("O duelo terminou.");
    await first.shot("finished-en-portrait");
    await second.shot("finished-pt-landscape");
}
