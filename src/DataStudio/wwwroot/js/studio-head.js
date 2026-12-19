/*
 * Data Studio's browser helpers that must run before the first paint.
 *
 * A classic script, like studio.js and for the same reason (D24: it is no `*.lib.module.js`, so no Blazor app in the process loads it), but
 * loaded in the <head> by the shell document, without `defer` or `async`: it blocks rendering, which is its whole purpose. studio.js
 * loads at the end of the <body>, and a browser paints the content it has parsed while it waits for a parser-blocking script, or when the
 * response arrives in chunks: a remembered section of the rail would be drawn open, and a remembered About hidden, until studio.js was
 * reached, and then restored, which moves everything under them. Restoring from here, with an observer on the document itself, restores
 * each element as the parser inserts it, in the observer's microtask and before anything is drawn.
 *
 * It holds `martenStudio.remember` and nothing else. Everything else is studio.js, which is loaded later and finds this defined.
 */
window.martenStudio = window.martenStudio || {};

(function martenStudioHeadHelpers() {
    "use strict";

    // What a visitor opens stays open, per browser: any region a button with data-ms-toggle="key" shows and hides (a page's About is the first, with the key "about:<page>"), and any <details data-ms-remember="key">. ONE localStorage item,
    // "ms_open", a JSON object of key to 1 (open) or 0 (closed) - and nowhere else: not martenStudio.prefs, which also writes a
    // cookie, because this is nothing the server needs on every request (the health mutes' comment says the same of theirs).
    // Nothing here talks to .NET: the server renders the panels closed and the browser opens the ones its visitor opened. Every
    // storage access is in a try, so a private window or blocked storage leaves the markup as rendered. It is bounded: past 200
    // keys the oldest are dropped. A toggle's key is the attribute's value as it is, and a <details> key is stored as "details:" and its
    // value; keys are named with a prefix so none is an integer-like name, which a JS object would order ahead of the rest and make
    // "the oldest" wrong.
    window.martenStudio.remember = window.martenStudio.remember || (function () {
        const storageKey = "ms_open";
        const limit = 200;

        // The panels a toggle controls that the document did not have yet when the toggle was restored: id to open. The About's button stands before its panel, so
        // the panel is restored by the pass that finds it in the document (flushWaiting, once a pass). An entry goes when its panel is found, whichever way it is (a
        // toggle that finds the panel itself drops it as well), and everything left goes when the document has been parsed, so a stale value never restores a later panel.
        const waiting = new Map();

        function read() {
            try {
                const text = window.localStorage.getItem(storageKey);
                const value = text ? JSON.parse(text) : null;
                return value && typeof value === "object" && !Array.isArray(value) ? value : {};
            }
            catch {
                return {};
            }
        }

        function store(key, open) {
            const state = read();
            delete state[key];
            state[key] = open ? 1 : 0;

            const keys = Object.keys(state);
            for (let i = 0; i < keys.length - limit; i++) {
                delete state[keys[i]];
            }

            try {
                window.localStorage.setItem(storageKey, JSON.stringify(state));
            }
            catch {
            }
        }

        function showPanel(panel, open) {
            if (open) {
                panel.removeAttribute("hidden");
            }
            else {
                panel.setAttribute("hidden", "");
            }
        }

        function setToggle(toggle, open) {
            const id = toggle.getAttribute("aria-controls") || "";
            const panel = document.getElementById(id);
            const wanted = open ? "true" : "false";
            if (toggle.getAttribute("aria-expanded") !== wanted) {
                toggle.setAttribute("aria-expanded", wanted);
            }

            if (panel) {
                showPanel(panel, open);
                waiting.delete(id);
            }
            else if (id !== "") {
                waiting.set(id, open);
            }

            // A region that appears or goes moves a workbench's result: ask for the measure now, so the frame requested from this click runs
            // before that frame's paint and the result is not drawn one frame too tall. The workbench is studio.js's and is defined later than this
            // file, so while the document is still being parsed there is none to ask, and the first measure is its own.
            const workbench = window.martenStudio.workbench;
            if (workbench && typeof workbench.refresh === "function") {
                workbench.refresh();
            }
        }

        function restoreToggle(toggle, state) {
            const stored = state[toggle.getAttribute("data-ms-toggle")];
            if (stored === 1 || stored === 0) {
                setToggle(toggle, stored === 1);
            }
        }

        function applyWithin(root, state) {
            const toggles = root.querySelectorAll("[data-ms-toggle]");
            for (const toggle of toggles) {
                restoreToggle(toggle, state);
            }

            const folds = root.querySelectorAll("details[data-ms-remember]");
            for (const fold of folds) {
                restoreFold(fold, state);
            }
        }

        // A fold that holds what is on screen (data-ms-current: a fold that holds what is on screen: the rail's section of the current page, or a filter fold with a filter in force) is opened on arrival (a load, or a navigation
        // that moves the attribute to it) whatever was stored, and that opening is not the visitor's choice, so nothing is stored. The others, and a fold that has
        // lost the attribute, take what the browser remembers. A visitor's own click on its summary folds it like any other and is stored.
        function restoreFold(fold, state) {
            if (fold.hasAttribute("data-ms-current")) {
                if (!fold.open) {
                    fold.open = true;
                }

                return;
            }

            const stored = state["details:" + fold.getAttribute("data-ms-remember")];
            if ((stored === 1 || stored === 0) && fold.open !== (stored === 1)) {
                fold.open = stored === 1;
            }
        }

        // One element the document has just gained, one of the top-most of its pass (the others are inside it, and its subtree is what the pass looks at): the element
        // itself when it is a toggle or a fold, and its subtree when it has elements in it.
        function restoreNode(node, state) {
            if (node.matches("[data-ms-toggle]")) {
                restoreToggle(node, state);
            }

            if (node.matches("details[data-ms-remember]")) {
                restoreFold(node, state);
            }

            if (node.firstElementChild) {
                applyWithin(node, state);
            }
        }

        // The panels some toggle was waiting for, once a pass: the ones that are in the document now are restored, and the rest keep waiting. There are none or one
        // or two, so this is a look-up of each and not a test of every inserted node.
        function flushWaiting() {
            for (const [id, open] of waiting) {
                const panel = document.getElementById(id);
                if (panel) {
                    showPanel(panel, open);
                    waiting.delete(id);
                }
            }
        }

        function apply() {
            if (document.body) {
                applyWithin(document.body, read());
            }
        }

        // The pass once the document is parsed: everything is restored from what is stored, and a panel that never came is no longer waited for.
        function settle() {
            apply();
            waiting.clear();
        }

        function start() {
            document.addEventListener("click", function (event) {
                const target = event.target;
                const toggle = target && target.nodeType === 1 && typeof target.closest === "function" ? target.closest("[data-ms-toggle]") : null;
                if (toggle) {
                    const open = toggle.getAttribute("aria-expanded") !== "true";
                    setToggle(toggle, open);
                    store(toggle.getAttribute("data-ms-toggle"), open);
                    return;
                }

                // What the visitor did, not what the server drew: the browser fires `toggle` for a <details open> that is merely parsed or
                // inserted, so the fold is stored from the click on its summary (a keyboard activation is a click too), which comes before
                // the element flips.
                const summary = target && target.nodeType === 1 && typeof target.closest === "function" ? target.closest("summary") : null;
                const fold = summary ? summary.parentElement : null;
                if (fold && typeof fold.matches === "function" && fold.matches("details[data-ms-remember]")) {
                    store("details:" + fold.getAttribute("data-ms-remember"), !fold.open);
                }
            });

            if (typeof window.MutationObserver === "function" && document.documentElement) {
                // On the document element, not the body: this runs in the <head>, before there is a body, and the parser's own inserts are restored in the
                // observer's microtask, before the browser paints them. The same pass restores what the interactive render inserts later. It only reads and sets
                // attributes (open, hidden, aria-expanded), none of which is in the attribute filter, which names data-ms-current alone (a fold that holds what is on screen: the rail's section of the current page, or a filter fold with a
                // filter in force): no loop.
                new window.MutationObserver(function (records) {
                    let state = null;
                    let added = null;
                    for (const record of records) {
                        if (record.type === "attributes") {
                            // data-ms-current moved to or from a fold (a fold that holds what is on screen: the rail's section of the current page, or a filter fold with a filter in force, changed): open the one the visitor arrived in, or give the one they left what is stored.
                            const target = record.target;
                            if (target && target.nodeType === 1 && typeof target.matches === "function" && target.matches("details[data-ms-remember]")) {
                                state = state || read();
                                restoreFold(target, state);
                            }

                            continue;
                        }

                        for (const node of record.addedNodes) {
                            if (node.nodeType === 1) {
                                added = added || new Set();
                                added.add(node);
                            }
                        }
                    }

                    // Only the top-most of the elements this pass was told about are restored: the parser inserts an element and then its children, in the same pass or the
                    // next, and an element whose parent is in the set is looked at with that parent's subtree (or, with the parent's own parent, with theirs), so a
                    // subtree is queried once however many of its elements are new. The parent alone is asked: one that is itself inside another is covered by that
                    // one, and an element that is no longer in the document is not restored.
                    if (added !== null) {
                        state = state || read();
                        for (const node of added) {
                            if (node.isConnected && !added.has(node.parentNode)) {
                                restoreNode(node, state);
                            }
                        }
                    }

                    flushWaiting();
                }).observe(document.documentElement, { childList: true, subtree: true, attributes: true, attributeFilter: ["data-ms-current"] });
            }

            // The safety net: once the document is parsed, whatever the observer did not see (a browser that does not deliver the parser's inserts, a panel whose toggle
            // is stored under a key the page gained late) is restored once.
            if (document.readyState === "loading") {
                document.addEventListener("DOMContentLoaded", settle, { once: true });
            }
            else {
                settle();
            }
        }

        // Opens or closes the region of the button with this key and remembers it; false when no such button is in the document.
        function set(key, open) {
            for (const toggle of document.querySelectorAll("[data-ms-toggle]")) {
                if (toggle.getAttribute("data-ms-toggle") === key) {
                    setToggle(toggle, open);
                    store(key, open);
                    return true;
                }
            }

            return false;
        }

        start();

        return {
            /* Applies what is stored to the page now, for a caller that drew markup the observer cannot see. */
            refresh: apply,
            /* Brings up the region of the data-ms-toggle button with this key, for a page that must do it itself. */
            show: function (key) { return set(key, true); },
            /* Closes it. */
            hide: function (key) { return set(key, false); }
        };
    })();
})();
