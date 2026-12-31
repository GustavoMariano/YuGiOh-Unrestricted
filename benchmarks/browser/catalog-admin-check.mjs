import { readFile, writeFile } from "node:fs/promises";
import { DatabaseSync } from "node:sqlite";
import { language, viewport } from "./frontend-check.mjs";

const fileInput = "[data-catalog-method=file] input[type=file]";
const box = "#catalog-text";
const query = selector => "document.querySelector(" + JSON.stringify(selector) + ")";
const firstId = 2_001_000_000;
const equivalentBytes = 2_197_580;
const categories = [
    ["Normal Monster", 485], ["Spirit Monster", 1], ["Effect Monster", 158], ["Fusion Monster", 58],
    ["Flip Effect Monster", 25], ["Ritual Monster", 15], ["Toon Monster", 4], ["Ritual Effect Monster", 2],
    ["Union Effect Monster", 2], ["Spell Card", 166], ["Trap Card", 85], ["Token", 6]
];

export async function selectCatalogFile(ui, path) {
    const name = path.split(/[\\/]/).at(-1);
    await ui.api("Page.bringToFront", {});
    await ui.until("document.readyState==='complete' && Boolean(" + query(fileInput+":enabled") + ")", "Catalog file control ready");
    const {root} = await ui.api("DOM.getDocument", {depth:1});
    const {nodeId} = await ui.api("DOM.querySelector", {nodeId:root.nodeId,selector:fileInput});
    await ui.api("DOM.setFileInputFiles", {nodeId,files:[path]});
    await ui.until(query(fileInput) + ".files[0]?.name===" + JSON.stringify(name), "Browser attached the requested JSON file");
    await ui.ev(query(fileInput) + ".dispatchEvent(new Event('change',{bubbles:true}))");
    await ui.until(query("[data-catalog-file-info]") + ".textContent.includes(" + JSON.stringify(name) + ")",
        "Selected file name and size");
}

export async function importCounts(ui, expected) {
    const checks = Object.entries(expected).map(([field, value]) =>
        query(`[data-catalog-count="${field}"]`) + ".textContent.replace(/[^0-9]/g,'')===" + JSON.stringify(String(value)));
    try {
        await ui.until(query("[data-catalog-import]") + ".getAttribute('aria-busy')==='false' && !" +
            query("[data-catalog-counts]") + ".hidden && " + checks.join(" && "), "Import counts " + JSON.stringify(expected));
    } catch (error) {
        const status = await ui.ev(query("[data-catalog-result]") + "?.innerText");
        throw Error(error.message + " · " + status);
    }
}

function representative(origin) {
    const cards = [];
    for (const [type, size] of categories) {
        for (let i = 0; i < size; i++) {
            const index = cards.length;
            const id = firstId + index;
            cards.push({
                id, type, name: index === 0 ? "Amostra Divina Única" : "Carta sintética " + index,
                desc: "Primeira linha da descrição.\nSegunda linha com Unicode 雪 e acentuação. " + "Descrição de teste. ".repeat(22),
                humanReadableCardType: type,
                frameType: "synthetic",
                race: type === "Spell Card" ? "Quick-Play" : type === "Trap Card" ? "Counter" : "Dragon",
                ...(type.endsWith("Monster") && {
                    atk: index < 2 ? -1 : index < 12 ? 0 : 1500,
                    def: index < 2 ? -1 : index < 10 ? 0 : 1200, level: index % 6 ? 4 : 5,
                    attribute: index < 2 ? "DIVINE" : "EARTH"
                }),
                card_images:[
                    {id:id+40_000, image_url:origin+"/img/card-back.jpg", image_url_small:origin+"/img/card-back.jpg"},
                    {id, image_url:origin+"/img/alternate-fixture.jpg"}
                ],
                card_prices:[{cardmarket_price:"0.00",tcgplayer_price:"0.00",ebay_price:"0.00",amazon_price:"0.00"}],
                card_sets:[{set_name:"Synthetic printing",set_code:"TEST-"+index,set_rarity:"Synthetic fixture"}]
            });
        }
    }
    const data = {data:cards, fixturePadding:""};
    data.fixturePadding = "x".repeat(equivalentBytes - Buffer.byteLength(JSON.stringify(data, null, 2)));
    const json = JSON.stringify(data, null, 2);
    if (cards.length !== 1007 || Buffer.byteLength(json) !== equivalentBytes) throw Error("Incorrect catalog fixture");
    return {cards,json};
}

async function populate(ui, content) {
    await ui.until("Boolean(" + query(box+":enabled") + ")", "Paste field ready");
    await ui.ev(query(box) + ".value=" + JSON.stringify(content));
}

export async function catalogAdministration(admin, common, directory, origin, realPath) {
    const {cards,json} = representative(origin);
    const path = directory+"/arquivo-catálogo clássico.json";
    await writeFile(path,json);
    await viewport(admin,[1440,960]);
    await admin.go("/lobby","Create Battle");
    await admin.until("Boolean(document.querySelector('nav a[href=\"/import-cards\"]'))","Administrative navigation");
    await admin.shot("navegacao-administrador");
    await common.go("/lobby","Create Battle");
    if (await common.ev("Boolean(document.querySelector('nav a[href=\"/import-cards\"]'))")) throw Error("Administrative navigation leaked");
    await common.shot("navegacao-usuario-comum");
    await common.go("/import-cards","This page is unavailable to this account.");
    const post = "fetch('/import-cards',{method:'POST',headers:{'Content-Type':'application/json'},body:'{}'}).then(r=>r.status)";
    if (await common.ev(post) !== 403) throw Error("Common user accessed catalog writes");

    await admin.go("/import-cards","Import a JSON file");
    await selectCatalogFile(admin,path);
    await admin.click("Remove file");
    await admin.until(query(fileInput)+".files.length===0","Selected file can be removed");
    await selectCatalogFile(admin,path);
    await admin.shot("importacao-arquivo");
    await admin.click("Import file");
    await importCounts(admin,{total:1007,inserted:1007,updated:0,unchanged:0,duplicates:0,invalid:0});
    await admin.shot("resultado-inicial");

    await populate(admin,json);
    await admin.shot("importacao-texto");
    await admin.click("Import pasted JSON");
    await importCounts(admin,{total:1007,inserted:0,updated:0,unchanged:1007,duplicates:0,invalid:0});
    await admin.shot("reimportacao");
    await admin.click("Clear text");
    await admin.until(query(box)+".value===''","Pasted text can be cleared");

    await admin.go("/decks","Create new deck");
    await admin.click("Create new deck");
    await admin.includes("No cards in this deck yet.");
    const editor = await admin.ev("location.pathname");
    const search = editor + "?q=" + encodeURIComponent(cards[0].name);
    await admin.go(search,"Search Results");
    await admin.click("View Details");
    await admin.until("document.querySelector('dialog .card-attributes')?.innerText.includes('DIVINE')","Elemental attribute");
    await admin.until("Array.from(document.querySelectorAll('dialog .card-attributes dd')).filter(e=>e.textContent==='?').length===2",
        "Undefined combat values");
    await admin.shot("detalhe-atributos");
    await admin.click("Close");
    await admin.click("Add to Main Deck");
    await admin.includes("× 1");

    const db = new DatabaseSync(directory+"/browser.sqlite");
    try {
        const original = db.prepare("SELECT Id FROM Cards WHERE CardId=?").get(firstId).Id;
        const linked = db.prepare("SELECT Id, CardId, Count FROM DeckCards WHERE CardId=?").get(original);
        if (!linked) throw Error("Deck reference not created");
        await viewport(admin,[390,844,true]);
        await admin.go("/import-cards","Paste JSON");
        await language(admin,"pt-BR");
        await populate(admin,"{");
        await admin.click("Importar JSON colado");
        await admin.includes("O conteúdo deve ser um JSON válido em UTF-8.");
        await admin.shot("validacao-mobile");
        await populate(admin,JSON.stringify({data:cards.slice(0,9).map(card=>({...card,race:"Divine-Beast"}))}));
        await admin.click("Importar JSON colado");
        await importCounts(admin,{total:9,updated:9,inserted:0,invalid:0});
        await admin.shot("atualizacao-mobile");
        const after = db.prepare("SELECT Id, Race, Attribute, Attack, Defense FROM Cards WHERE CardId=?").get(firstId);
        if (after.Id !== original || after.Race !== "Divine-Beast" || after.Attribute !== "DIVINE" || after.Attack !== -1 || after.Defense !== -1)
            throw Error("Updated stored card differs");
        const retained = db.prepare("SELECT Id, CardId, Count FROM DeckCards WHERE CardId=?").get(original);
        if (JSON.stringify(retained) !== JSON.stringify(linked)) throw Error("Update changed the deck relation");
        const unique = db.prepare("SELECT count(*) AS total, count(DISTINCT CardId) AS uniqueIds FROM Cards WHERE CardId>=?").get(firstId);
        if (unique.total !== 1007 || unique.uniqueIds !== 1007) throw Error("Synthetic identity totals differ");
        await admin.go(search,"Resultados da busca");
        await admin.click("Ver detalhes");
        await admin.until("document.querySelector('dialog .card-attributes')?.innerText.includes('Besta Divina')","Updated mobile details");
        await admin.shot("detalhe-mobile");

        if (realPath) {
            const real = await readFile(realPath);
            if (real.length !== equivalentBytes || JSON.parse(real.toString("utf8").replace(/^\uFEFF/,"")).data.length !== 1007)
                throw Error("Unexpected real catalog fixture");
            await admin.go("/import-cards","Importar arquivo JSON");
            await selectCatalogFile(admin,realPath);
            await admin.click("Importar arquivo");
            await importCounts(admin,{total:1007,inserted:1007,invalid:0,duplicates:0});
            await admin.click("Importar arquivo");
            await importCounts(admin,{total:1007,inserted:0,updated:0,unchanged:1007,invalid:0});
            const realRows = JSON.parse(real.toString("utf8").replace(/^\uFEFF/,"")).data;
            const stored = db.prepare("SELECT CardId, Type, Race, Attribute, Attack, Defense, Level, ImageUrl FROM Cards WHERE CardId=?");
            for (const card of realRows) {
                const item = stored.get(card.id);
                const type = card.type === "Spell Card" ? 1 : card.type === "Trap Card" ? 2 : 0;
                if (!item || item.Type !== type || item.Race !== (card.race ?? null) || item.Attribute !== (card.attribute ?? null) ||
                    item.Attack !== (card.atk ?? null) || item.Defense !== (card.def ?? null) ||
                    item.Level !== (card.level ?? null) || item.ImageUrl !== (card.card_images?.[0]?.image_url ?? ""))
                    throw Error("Real catalog mapping differed for ID " + card.id);
            }
        }

        db.exec("UPDATE Users SET IsAdmin=0 WHERE IsAdmin=1");
        await admin.go("/import-cards","Esta página está indisponível para esta conta.");
        if (await admin.ev(post) !== 403) throw Error("Revoked session retained catalog permission");
    } finally { db.close(); }
}
