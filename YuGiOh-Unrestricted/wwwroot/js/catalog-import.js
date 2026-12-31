(() => {
    function fileInfo(form) {
        const file = form.elements.catalogFile.files[0];
        const info = form.querySelector("[data-catalog-file-info]");
        const number = new Intl.NumberFormat(document.documentElement.lang);
        info.textContent = file ? `${file.name} · ${number.format(file.size)} B` : info.dataset.empty;
    }

    document.addEventListener("change", event => {
        if (event.target.matches("[data-catalog-method] input[type=file]")) fileInfo(event.target.form);
    });

    document.addEventListener("click", event => {
        const button = event.target.closest("[data-catalog-clear]");
        if (!button) return;
        const form = button.form;
        if (form.dataset.catalogMethod === "file") {
            form.elements.catalogFile.value = "";
            fileInfo(form);
        } else {
            const text = form.querySelector("textarea");
            text.value = "";
            text.focus();
        }
    });

    document.addEventListener("submit", async event => {
        const form = event.target;
        if (!form.matches("[data-catalog-method]")) return;
        event.preventDefault();
        const panel = form.closest("[data-catalog-import]");
        if (panel.getAttribute("aria-busy") === "true") return;

        const result = panel.querySelector("[data-catalog-result]");
        const counts = result.querySelector("[data-catalog-counts]");
        const issues = result.querySelector("[data-catalog-issues]");
        const message = code => panel.querySelector(`[data-catalog-message="${code}"]`)?.textContent;
        const status = (code, error = false) => {
            result.hidden = false;
            result.classList.toggle("error", error);
            result.querySelector("[data-catalog-status]").textContent = message(code) ?? message("failed");
        };
        counts.hidden = issues.hidden = true;
        issues.replaceChildren();

        const fileMethod = form.dataset.catalogMethod === "file";
        const refresh = form.dataset.catalogMethod === "refresh";
        const file = fileMethod ? form.elements.catalogFile.files[0] : null;
        if (fileMethod && !file) { status("choose", true); return; }
        if (file && !/\.json$/i.test(file.name)) { status("file", true); return; }
        const body = refresh ? undefined : file ?? new Blob([form.querySelector("textarea").value], { type: "application/json" });
        if (!refresh && !body.size) { status(fileMethod ? "format" : "paste", true); return; }
        if (!refresh && body.size > Number(panel.dataset.limit)) { status("size", true); return; }

        const headers = {
            "Content-Type": "application/json",
            "RequestVerificationToken": form.elements.__RequestVerificationToken.value
        };
        if (file) headers["X-Catalog-Filename"] = encodeURIComponent(file.name);
        if (!refresh) headers["X-Catalog-Language"] = form.elements.catalogLanguage.value;
        const mode = refresh && form.elements.mode.value === "full" ? "full" : "missing";

        panel.setAttribute("aria-busy", "true");
        const controls = panel.querySelectorAll("fieldset");
        for (const control of controls) control.disabled = true;
        status(refresh ? "refreshing" : "processing");
        try {
            const response = await fetch(refresh ? form.action + "/" + mode : form.action,
                { method: "POST", headers, body, credentials: "same-origin" });
            if (response.status === 401 || response.status === 403) { status("forbidden", true); return; }
            if (response.status === 413) { status("size", true); return; }
            const data = await response.json();
            if (!response.ok) {
                const known = ["token", "format", "file", "data", "empty", "persist", "busy"];
                status(known.includes(data.error) ? data.error : "failed", true);
                return;
            }
            showResult(data);
        } catch {
            status("failed", true);
        } finally {
            for (const control of controls) control.disabled = false;
            panel.setAttribute("aria-busy", "false");
        }

        function showResult(data) {
            const number = new Intl.NumberFormat(document.documentElement.lang);
            if (refresh) status(data.errors ? "refresh-errors" : "refreshed", data.errors > 0);
            else status(data.total === data.invalid ? "invalid" : data.invalid ? "partial" : "success", data.total === data.invalid);
            const totalLabel = counts.querySelector("[data-catalog-label=total]");
            totalLabel.textContent = refresh ? totalLabel.dataset.refreshLabel : message("records");
            for (const target of counts.querySelectorAll("[data-catalog-count]")) {
                const value = data[target.dataset.catalogCount];
                target.parentElement.hidden = value === undefined;
                target.textContent = value === undefined ? "" : number.format(value);
            }
            counts.hidden = false;
            if (refresh) return;
            for (const issue of data.issues) {
                const label = message(issue.cardId === null ? "record" : "record-id")
                    .replace("{0}", number.format(issue.position)).replace("{1}", String(issue.cardId));
                const item = document.createElement("li");
                item.textContent = label + " — " + message(issue.code);
                issues.append(item);
            }
            if (data.invalid > data.issues.length) {
                const more = document.createElement("li");
                more.textContent = message("more").replace("{0}", number.format(data.invalid - data.issues.length));
                issues.append(more);
            }
            issues.hidden = issues.childElementCount === 0;
        }
    });
})();
