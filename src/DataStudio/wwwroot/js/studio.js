/*
 * Data Studio's browser helpers.
 *
 * Deliberately NOT a Blazor JS initializer. A file named `*.lib.module.js` in a package's wwwroot, which
 * exports `afterWebStarted`, is loaded by Blazor from every referenced RCL into every Blazor app in the
 * process. A host that runs its own Blazor Server app would therefore fetch it from the *site root* on
 * every page it served, including pages that have nothing to do with the studio; where the shell's
 * AuthorizationPolicy is set, that path is authorized too, so the fetch would be redirected to the login
 * page, come back as text/html, and the browser would log a MIME-type error on every page load - the
 * host's unauthenticated login page included. Registering the studio must never change how the host
 * behaves, and that is the host's own app executing a script belonging to something it had only
 * referenced (issue #2).
 *
 * So it is an ordinary classic script, loaded by the studio's own shell from a path that is relative
 * to the studio-rooted <base href>. Only the studio's pages ask for it, it resolves under whatever mount
 * path the studio was given, and a host that never opens the studio never fetches it.
 *
 * It runs at the end of <body>, which is earlier than `afterWebStarted` would: the prerendered DOM is
 * parsed, so applyRememberedTheme below still has .ms-studio elements to find, and the globals are all
 * defined before blazor.web.js starts the circuit that calls them. Every assignment is `x = x || {...}`
 * and every enhance* is idempotent, so re-running it costs nothing.
 */
(function martenStudioBrowserHelpers() {
    // A classic script is not strict by default, so strictness is asked for rather than inherited: nothing
    // in here behaves differently under it today, and a future typo should keep throwing rather than
    // quietly minting a global.
    "use strict";

    window.martenStudio = window.martenStudio || {};

    window.martenStudio.prefs = window.martenStudio.prefs || {
        get: function (key) {
            try {
                const localStorageValue = window.localStorage.getItem(key);
                if (localStorageValue) {
                    return localStorageValue;
                }
            }
            catch {
            }

            const encodedKey = encodeURIComponent(key) + "=";
            const cookieParts = document.cookie ? document.cookie.split("; ") : [];
            for (const cookiePart of cookieParts) {
                if (!cookiePart.startsWith(encodedKey)) {
                    continue;
                }

                return decodeURIComponent(cookiePart.substring(encodedKey.length));
            }

            return null;
        },
        set: function (key, value) {
            try {
                window.localStorage.setItem(key, value);
            }
            catch {
            }

            const basePath = new URL(document.baseURI).pathname;
            const encodedKey = encodeURIComponent(key);
            const encodedValue = encodeURIComponent(value);
            document.cookie = encodedKey + "=" + encodedValue + "; path=" + basePath + "; max-age=31536000; samesite=lax";
        }
    };

    // The browser's own time zone, as the IANA id it reports ("Europe/Helsinki"), for a visitor who has chosen none: the circuit asks once when it
    // starts and uses the id if the server knows it. Read from the browser's own settings; nothing is stored and nothing is sent anywhere else.
    window.martenStudio.timeZone = window.martenStudio.timeZone || {
        get: function () {
            try {
                return Intl.DateTimeFormat().resolvedOptions().timeZone || null;
            }
            catch {
                return null;
            }
        }
    };

    // The theme, applied before anything else this module does.
    //
    // StudioState is scoped and the circuit's scope is not the request's: it has no HttpContext, so the
    // cookie that themed the prerendered page is invisible to the circuit and the studio flashed from
    // dark to light the moment the circuit attached. The server side of that is fixed by carrying the
    // prerendered theme across as persisted component state; this is the half that covers a preference
    // stored only in localStorage, and it runs here - synchronously, on the prerendered DOM - so the
    // flash is over before the first interactive render arrives.
    (function applyRememberedTheme() {
        let theme = null;
        try {
            theme = window.martenStudio.prefs.get("ms_theme");
        }
        catch {
            return;
        }

        if (theme !== "light" && theme !== "dark" && theme !== "system") {
            return;
        }

        for (const element of document.querySelectorAll(".ms-studio")) {
            element.setAttribute("data-theme", theme);
        }
    })();

    // The density (#206), applied where and when the theme is, for the same reason: the cookie seeds the prerendered page and this covers a
    // choice stored only in localStorage. An unknown value is left alone: the server's attribute (comfortable unless the visitor chose
    // otherwise) stays.
    (function applyRememberedDensity() {
        let density = null;
        try {
            density = window.martenStudio.prefs.get("ms_density");
        }
        catch {
            return;
        }

        if (density !== "comfortable" && density !== "compact") {
            return;
        }

        for (const element of document.querySelectorAll(".ms-studio")) {
            element.setAttribute("data-density", density);
        }
    })();

    window.martenStudio.clipboard = window.martenStudio.clipboard || {
        copyText: async function (text) {
            const normalized = text ?? "";
            try {
                if (navigator.clipboard && navigator.clipboard.writeText) {
                    await navigator.clipboard.writeText(normalized);
                    return true;
                }
            }
            catch {
            }

            try {
                const textArea = document.createElement("textarea");
                textArea.value = normalized;
                textArea.setAttribute("readonly", "");
                textArea.style.position = "fixed";
                textArea.style.opacity = "0";
                textArea.style.pointerEvents = "none";
                document.body.appendChild(textArea);
                textArea.select();
                textArea.setSelectionRange(0, normalized.length);
                const copied = document.execCommand("copy");
                document.body.removeChild(textArea);
                return copied;
            }
            catch {
                return false;
            }
        }
    };

    // Page visibility, so a page that polls can stop while nobody is looking at it. One listener for the
    // whole document however many components ask, removed again once the last watcher goes, so a circuit
    // that closes leaves nothing behind.
    //
    // Watchers are keyed on a string token the .NET side generates, NOT on the DotNetObjectReference.
    // Blazor marshals a DotNetObjectReference as an id and materialises a *new* JS wrapper object for
    // every call, so the object that arrives at unwatch is never the object that arrived at watch: a Set
    // keyed on it could add but never remove, the visibilitychange listener stayed attached for the life
    // of the page, and every closed circuit left another dead reference in it.
    //
    // invokeMethodAsync returns a promise, so a call on a disposed reference rejects rather than throwing:
    // the synchronous catch below never saw it and the dead watcher was never dropped. Hence the .catch().
    window.martenStudio.visibility = window.martenStudio.visibility || (function () {
        const watchers = new Map();
        let listening = false;

        function drop(token) {
            if (watchers.delete(token) && watchers.size === 0) {
                stop();
            }
        }

        function notify() {
            const hidden = document.hidden === true;
            for (const entry of Array.from(watchers)) {
                const token = entry[0];
                const watcher = entry[1];
                try {
                    const pending = watcher.invokeMethodAsync("OnVisibilityChanged", hidden);
                    if (pending && typeof pending.catch === "function") {
                        // The circuit went away without unwatching. Drop it rather than rejecting on
                        // every visibility change for the rest of the page's life.
                        pending.catch(function () { drop(token); });
                    }
                }
                catch {
                    drop(token);
                }
            }

            if (watchers.size === 0) {
                stop();
            }
        }

        function start() {
            if (listening) {
                return;
            }

            document.addEventListener("visibilitychange", notify);
            listening = true;
        }

        function stop() {
            if (!listening) {
                return;
            }

            document.removeEventListener("visibilitychange", notify);
            listening = false;
        }

        return {
            /*
             * watch(token, dotNetRef) - the token is what unwatch(token) is called with later. There is
             * no one-argument form: a DotNetObjectReference cannot be matched back to the one handed in,
             * so a caller that passes only a reference has no way to unregister itself.
             */
            watch: function (token, dotNetRef) {
                if (!dotNetRef || typeof token !== "string" || watchers.has(token)) {
                    return document.hidden === true;
                }

                watchers.set(token, dotNetRef);
                start();
                return document.hidden === true;
            },
            unwatch: function (token) {
                if (typeof token !== "string") {
                    return;
                }

                drop(token);
            },
            /* isHidden() - whether the tab is hidden right now: what a page asks after its connection returned, when it may have missed a change. */
            isHidden: function () {
                return document.hidden === true;
            }
        };
    })();

    // Where the focus goes when the studio's own drawing takes away what had it (5.3a). A button that goes while it runs, a prompt that
    // closes and a page whose heading is drawn after its data all leave the focus on <body>, where the next Tab starts from the top of the
    // page. Nothing here takes a focus that is somewhere: the visitor put it there.
    //
    // lost()            whether the focus is nowhere.
    // ifLost(element)   focuses `element` when the focus is nowhere: after a run, whose button went with it.
    // first(selector)   focuses the first element the selector finds: the button a closed prompt was opened from.
    // heading()         after a navigation: focuses the h1 once it is drawn, and the one that takes its place. <FocusOnNavigate> looks for it
    //                   once, right after the navigation, and a page that reads first has none yet or one that says less.
    //
    // A pressed button that goes off, or goes, takes the focus with it. One that comes on again gets it back, and so does the pager's button
    // that a page drawn anew has in its place. One that does not leaves the focus to the element its `data-ms-focus-after` selects (beside it
    // first, then anywhere): the pager's other end, the box a "Clear" has emptied. Enter held down on the one does not press the other.
    window.martenStudio.focus = window.martenStudio.focus || (function () {
        // Ends the wait for a late heading, while there is one.
        let cancelWait = null;

        function stopWaiting() {
            if (cancelWait) {
                cancelWait();
                cancelWait = null;
            }
        }

        function lost() {
            const active = document.activeElement;
            return !active || active === document.body || active === document.documentElement;
        }

        // A touch screen opens its keyboard over the page for a focused text box, and would cover what the visitor asked for.
        function covers(element) {
            const touch = typeof window.matchMedia === "function" && window.matchMedia("(pointer: coarse)").matches;
            return touch && !!element && element.matches("input, textarea") && !window.martenStudio.inputModality.isKeyboard();
        }

        function to(element) {
            if (!element || !element.isConnected || element.disabled || typeof element.focus !== "function") {
                return false;
            }

            element.focus({ preventScroll: true });
            return document.activeElement === element;
        }

        // Ends the watch over the last pressed button, while there is one.
        let release = null;

        // What took the focus from a pressed button, until the next key that is not the held one's repeat.
        let handedTo = null;

        function follow(button) {
            const selector = button.dataset.msFocusAfter;
            const parent = button.parentElement;
            const again = button.dataset.page && ".ms-pager [data-page='" + button.dataset.page + "']";
            const watcher = new window.MutationObserver(function () {
                const active = document.activeElement;
                if (active === button ? !button.disabled : !lost()) {
                    // Nothing has happened to the button yet, or the focus is elsewhere by now, which is for the page or the visitor to say.
                    if (active !== button) {
                        release();
                    }

                    return;
                }

                // What is beside a button that went with the page around it went too.
                const beside = parent && parent.isConnected ? parent : null;
                const after = selector && ((beside && beside.querySelector(selector)) || document.querySelector(selector));
                if (to(button) || (!beside && again && to(document.querySelector(again)))) {
                    release();
                } else if (after && !covers(after) && to(after)) {
                    handedTo = after;
                    release();
                }
            });

            release = function () {
                watcher.disconnect();
                release = null;
            };

            watcher.observe(document.body, { childList: true, subtree: true, attributes: true, attributeFilter: ["disabled"] });
        }

        if (typeof window.MutationObserver === "function") {
            document.addEventListener("click", function (event) {
                if (release) {
                    release();
                }

                const button = event.target && typeof event.target.closest === "function" ? event.target.closest(".ms-studio button") : null;
                if (button && document.activeElement === button) {
                    follow(button);
                }
            }, true);

            document.addEventListener("keydown", function (event) {
                if (!event.repeat) {
                    handedTo = null;
                } else if (event.key === "Enter" && handedTo && event.target === handedTo) {
                    event.preventDefault();
                }
            }, true);
        }

        return {
            lost: lost,
            ifLost: function (element) {
                if (!lost() || covers(element) || !to(element)) {
                    return false;
                }

                handedTo = element;
                return true;
            },
            first: function (selector) {
                return to(document.querySelector(selector));
            },
            heading: function () {
                stopWaiting();

                if (typeof window.MutationObserver !== "function") {
                    return false;
                }

                // A page with a heading has it focused by now. One without leaves the focus on the link that led here, which gives it up.
                const before = document.querySelector("h1") ? null : document.activeElement;
                const watcher = new window.MutationObserver(function () {
                    const heading = document.querySelector("h1");
                    if (heading && (lost() || document.activeElement === before)) {
                        if (!heading.hasAttribute("tabindex")) {
                            heading.setAttribute("tabindex", "-1");
                        }

                        to(heading);
                    }
                });
                const timer = window.setTimeout(stopWaiting, 30000);

                // The first key or press of the visitor ends the wait: from then on the focus is theirs.
                cancelWait = function () {
                    watcher.disconnect();
                    window.clearTimeout(timer);
                    document.removeEventListener("keydown", stopWaiting, true);
                    document.removeEventListener("pointerdown", stopWaiting, true);
                };

                watcher.observe(document.body, { childList: true, subtree: true });
                document.addEventListener("keydown", stopWaiting, true);
                document.addEventListener("pointerdown", stopWaiting, true);
                return true;
            }
        };
    })();

    // Native modal dialogs (1.2-A11Y). Every studio dialog is a <dialog class="ms-modal"> that the server renders with the `open`
    // attribute - which is today's overlay, drawn by the stylesheet - and that this script upgrades to a real modal with showModal():
    // the browser then makes the rest of the page inert and keeps Tab inside, and the script moves focus to the element marked
    // `data-ms-dialog-focus` (Cancel, or "Back to the editor", for an action that cannot be undone; the typed-confirmation box when there
    // is one; never a button that saves or deletes), turns Esc into the component's own Cancel, and puts focus back on the control that opened the dialog when
    // the dialog goes. A page where this script (or the browser's showModal) is missing keeps the overlay it always had: the
    // upgrade is the only thing that is lost, which is why the server never waits for it.
    //
    // present(id, ref)   upgrades one server-rendered dialog; `ref` is the component's DotNetObjectReference (Esc calls its
    //                    OnEscapeAsync), or null for a dialog that is only ever shown and closed here (the shortcut sheet).
    // release(id)        the component is done with the dialog (closed, or disposed): closes it if it is still in the page and
    //                    restores focus. Safe to call twice, or for a dialog that was never presented.
    // openStatic(id)     shows a dialog that is always in the page, for `?`.
    window.martenStudio.dialog = window.martenStudio.dialog || (function () {
        const live = new Map();
        const focusable = "a[href], button:not([disabled]), input:not([disabled]):not([type='hidden']), select:not([disabled]), "
            + "textarea:not([disabled]), summary, [tabindex]:not([tabindex='-1'])";
        let lastActivator = null;

        // Safari does not focus a button on click, so the control that opened a dialog is not always document.activeElement.
        document.addEventListener("click", function (event) {
            const target = event.target;
            if (!target || typeof target.closest !== "function") {
                return;
            }

            const activator = target.closest("button, a[href], summary, [role='button']");
            if (activator && !activator.closest("dialog.ms-modal")) {
                lastActivator = activator;
            }
        }, true);

        function invokerNow() {
            const active = document.activeElement;
            if (active && active !== document.body && active !== document.documentElement && !active.closest("dialog.ms-modal")) {
                return active;
            }

            return lastActivator && lastActivator.isConnected ? lastActivator : null;
        }

        function usable(element) {
            return !!element && element.isConnected && !element.disabled && typeof element.focus === "function"
                && element.getClientRects().length > 0;
        }

        function focusElement(element) {
            // A row or a heading is not focusable by nature; tabindex="-1" makes it a target for script and keeps it out of the Tab order.
            if (!element.matches(focusable) && !element.hasAttribute("tabindex")) {
                element.setAttribute("tabindex", "-1");
            }

            try {
                element.focus({ preventScroll: true });
            }
            catch {
            }
        }

        // Where focus goes when the control that opened the dialog is gone or disabled (a confirmed operation can remove its row), so
        // that it is never left on <body> (1.2-FINAL-FIX): the same row's first usable control, else the row itself, else the page's
        // main heading, else the main region.
        function fallbackTarget(state) {
            let row = state.row && state.row.isConnected ? state.row : null;
            if (!row && state.rowId) {
                row = document.getElementById(state.rowId);
            }

            if (row) {
                return Array.prototype.find.call(row.querySelectorAll(focusable), usable) || row;
            }

            return document.querySelector("main h1, h1, [role='main'] h1")
                || document.querySelector("main, [role='main'], .ms-main");
        }

        // The page re-renders after a confirmation (the control that opened it can be replaced, or disabled, once the operation starts), and a browser
        // moves focus to <body> when the element that has it goes. So for a few seconds after the dialog closed, a focus that is nowhere
        // is put on the fallback; the first key or pointer press of the visitor ends it, and focus that is somewhere is never touched.
        function settle(state) {
            if (state.settling) {
                return;
            }

            state.settling = true;
            let ticks = 0;
            let timer = 0;
            const recover = function () {
                if (window.martenStudio.focus.lost()) {
                    const target = fallbackTarget(state);
                    if (target) {
                        focusElement(target);
                    }
                }
            };

            // After every DOM change as well as on the clock: a re-render that replaces the focused control is put right before the browser
            // paints or anything samples focus, not up to a tick later.
            const watcher = typeof MutationObserver === "function" && document.body ? new MutationObserver(recover) : null;
            if (watcher) {
                watcher.observe(document.body, { childList: true, subtree: true, attributes: true, attributeFilter: ["disabled"] });
            }

            const stop = function () {
                clearInterval(timer);
                if (watcher) {
                    watcher.disconnect();
                }

                document.removeEventListener("keydown", stop, true);
                document.removeEventListener("pointerdown", stop, true);
            };

            document.addEventListener("keydown", stop, true);
            document.addEventListener("pointerdown", stop, true);
            timer = setInterval(function () {
                ticks++;
                recover();

                if (ticks >= 60) {
                    stop();
                }
            }, 50);
        }

        // Only when focus is nowhere: a page that has already moved it on (FocusOnNavigate puts it on the new heading) keeps it.
        function restore(state) {
            if (!state) {
                return;
            }

            if (window.martenStudio.focus.lost()) {
                if (usable(state.invoker)) {
                    focusElement(state.invoker);
                }
                else {
                    const target = fallbackTarget(state);
                    if (target) {
                        focusElement(target);
                    }
                }
            }

            settle(state);
        }

        function tabbable(dialog) {
            return Array.prototype.filter.call(dialog.querySelectorAll(focusable), function (element) {
                return element.getClientRects().length > 0 && getComputedStyle(element).visibility !== "hidden";
            });
        }

        // The browser already keeps Tab out of the inert page; this keeps it from leaving through the browser's own chrome too, so
        // the dialog is a loop in every browser.
        function onKeyDown(event) {
            if (event.key !== "Tab" || event.ctrlKey || event.altKey || event.metaKey) {
                return;
            }

            const dialog = event.currentTarget;
            const items = tabbable(dialog);
            if (items.length === 0) {
                event.preventDefault();
                return;
            }

            const first = items[0];
            const last = items[items.length - 1];
            const active = document.activeElement;

            if (event.shiftKey && (active === first || active === dialog)) {
                event.preventDefault();
                last.focus();
            }
            else if (!event.shiftKey && active === last) {
                event.preventDefault();
                first.focus();
            }
        }

        function tell(state) {
            if (!state || !state.ref || state.released) {
                return;
            }

            try {
                const pending = state.ref.invokeMethodAsync("OnEscapeAsync");
                if (pending && typeof pending.catch === "function") {
                    pending.catch(function () { });
                }
            }
            catch {
                // The circuit has gone; the dialog goes with the page.
            }
        }

        function wire(dialog) {
            if (dialog.dataset.msDialogWired === "true") {
                return;
            }

            dialog.dataset.msDialogWired = "true";
            dialog.addEventListener("keydown", onKeyDown);

            // Esc. A component-driven dialog runs its own Cancel and leaves the closing to the server; a static one closes itself.
            dialog.addEventListener("cancel", function (event) {
                const state = live.get(dialog.id);
                if (state && state.ref) {
                    event.preventDefault();
                    tell(state);
                }
            });

            // The browser closed the dialog by itself (a second Esc is allowed through whatever cancel did): a component-driven one
            // is told, so the server's idea of "open" does not outlive the browser's; a static one has only focus to give back.
            dialog.addEventListener("close", function () {
                // The event can be delivered late - after the same dialog has been shown again - and then it is about the earlier
                // closing, which was dealt with when it happened.
                const state = live.get(dialog.id);
                if (!state || state.released || dialog.open) {
                    return;
                }

                if (state.ref) {
                    tell(state);
                }
                else {
                    live.delete(dialog.id);
                    restore(state);
                }
            });
        }

        function moveFocus(dialog) {
            const target = dialog.querySelector("[data-ms-dialog-focus]");
            if (target && !target.disabled && typeof target.focus === "function") {
                target.focus();
            }
        }

        function present(dialog, ref) {
            if (!dialog || dialog.tagName !== "DIALOG" || typeof dialog.showModal !== "function" || !dialog.id) {
                return false;
            }

            const known = live.get(dialog.id);
            if (known && known.dialog === dialog && dialog.isConnected && dialog.open) {
                return true;
            }

            const invoker = invokerNow();

            try {
                // showModal() throws on a dialog that is already open, and the server renders it open.
                if (dialog.hasAttribute("open")) {
                    dialog.removeAttribute("open");
                }

                dialog.showModal();
            }
            catch {
                dialog.setAttribute("open", "");
                return false;
            }

            const row = invoker && typeof invoker.closest === "function" ? invoker.closest("tr") : null;
            const state = { dialog: dialog, invoker: invoker, row: row, rowId: row ? row.id : "", ref: ref || null, released: false, settling: false, watcher: null };
            live.set(dialog.id, state);

            // The server removes the dialog from the page and only afterwards tells us (release, one round trip later), and the browser
            // moves focus to <body> the moment the element that has it goes. So the removal itself is watched, and focus is put back at
            // once (1.2-FINAL-FIX) - release finds it already there.
            if (ref && typeof MutationObserver === "function" && document.body) {
                state.watcher = new MutationObserver(function () {
                    if (!dialog.isConnected) {
                        state.watcher.disconnect();
                        state.watcher = null;
                        if (!state.released) {
                            restore(state);
                        }
                    }
                });
                state.watcher.observe(document.body, { childList: true, subtree: true });
            }

            wire(dialog);
            moveFocus(dialog);
            return true;
        }

        return {
            present: function (id, ref) {
                return present(typeof id === "string" ? document.getElementById(id) : null, ref);
            },
            release: function (id) {
                const state = live.get(id);
                if (!state) {
                    return false;
                }

                state.released = true;
                live.delete(id);
                if (state.watcher) {
                    state.watcher.disconnect();
                    state.watcher = null;
                }

                // Disposed with the page still showing the dialog: the page is inert until it is closed, and focus cannot go back to
                // a control that is inert.
                const dialog = document.getElementById(id);
                if (dialog && dialog.tagName === "DIALOG" && dialog.open && typeof dialog.close === "function") {
                    dialog.close();
                }

                restore(state);
                return true;
            },
            openStatic: function (id) {
                const dialog = typeof id === "string" ? document.getElementById(id) : null;
                return present(dialog, null);
            },
            /* Whether any studio dialog is open as a modal right now - the shortcut sheet does not stack on one. */
            isOpen: function () {
                for (const state of live.values()) {
                    if (state.dialog.isConnected && state.dialog.open) {
                        return true;
                    }
                }

                return false;
            }
        };
    })();

    // The shortcut sheet's `?`, and the Close button of any dialog that carries one (1.2-A11Y). Both are plain markup hooks: the
    // sheet is part of the shell, so it works before the circuit connects and after it goes. `?` is ignored where it is a character
    // being typed - a text field, a textarea, a select, anything contenteditable, an ARIA textbox - and while a dialog is open.
    window.martenStudio.shortcuts = window.martenStudio.shortcuts || (function () {
        const nonText = ["button", "checkbox", "color", "file", "image", "radio", "range", "reset", "submit"];

        function isTyping(target) {
            if (!target || target.nodeType !== 1) {
                return false;
            }

            if (target.isContentEditable) {
                return true;
            }

            const field = target.closest("input, textarea, select, [contenteditable=''], [contenteditable='true'], [role='textbox'], [role='combobox'], [role='searchbox']");
            if (!field) {
                return false;
            }

            return field.tagName !== "INPUT" || nonText.indexOf((field.getAttribute("type") || "text").toLowerCase()) < 0;
        }

        // Shared with Find's `/` and Ctrl+K (below): the same question, so the two never disagree about where a key is a character.
        window.martenStudio.isTypingTarget = isTyping;

        document.addEventListener("keydown", function (event) {
            if (event.key !== "?" || event.ctrlKey || event.altKey || event.metaKey || event.defaultPrevented || event.isComposing) {
                return;
            }

            if (isTyping(event.target) || window.martenStudio.dialog.isOpen() || document.querySelector("dialog.ms-modal[open]")) {
                return;
            }

            if (window.martenStudio.dialog.openStatic("ms-shortcuts")) {
                event.preventDefault();
            }
        });

        document.addEventListener("click", function (event) {
            const target = event.target;
            const close = target && typeof target.closest === "function" ? target.closest("[data-ms-dialog-close]") : null;
            const dialog = close ? close.closest("dialog") : null;
            if (dialog && typeof dialog.close === "function") {
                dialog.close();
            }
        });

        return {};
    })();

    // The reconnect dialog (ReconnectDialog.razor): Blazor says what state the lost connection is in, with an event on the element, and
    // this shows it. Everything here runs with no circuit. The states are Blazor's own but for its "retrying", which is two things to a
    // visitor: an attempt that is running (rejoining) and the pause before the next one (waiting).
    window.martenStudio.reconnect = window.martenStudio.reconnect || (function () {
        const dialog = document.getElementById("components-reconnect-modal");
        if (!dialog) {
            return {};
        }

        // null while the page is connected.
        let current = null;

        function open() {
            if (dialog.open && dialog.isConnected) {
                return;
            }

            // A dialog that went from the page with the markup around it still says it is open.
            if (dialog.open) {
                dialog.close();
            }

            // The theme, the density and the font are .ms-studio's. Last in it, where the circuit's own rendering never looks.
            const studio = document.querySelector(".ms-studio");
            (studio || document.body).appendChild(dialog);
            window.martenStudio.dialog.openStatic(dialog.id);
        }

        function show(state) {
            const changed = state !== current;
            current = state;

            if (changed) {
                for (const part of dialog.querySelectorAll("[data-ms-when]")) {
                    part.hidden = !part.dataset.msWhen.split(" ").includes(state);
                }
            }

            open();

            // Focus goes to the button when there is one to press, and to the panel when that button has gone. Not on every second of the countdown.
            if (changed) {
                (dialog.querySelector(".ms-btn-primary:not([hidden])") || dialog.querySelector(".ms-reconnect")).focus();
            }
        }

        function hide() {
            current = null;
            if (dialog.open) {
                dialog.close();
            }
        }

        // What Blazor's own dialog does: false means the server answered and no longer has the session, so only a new page helps; an
        // exception means it did not answer.
        async function attempt(connect, failure) {
            show("rejoining");
            try {
                if (await connect()) {
                    hide();
                }
                else {
                    window.location.reload();
                }
            }
            catch {
                show(failure);
            }
        }

        const actions = {
            retry: function () {
                return attempt(async function () { return await window.Blazor.reconnect() || await window.Blazor.resumeCircuit(); }, "failed");
            },
            resume: function () {
                return attempt(function () { return window.Blazor.resumeCircuit(); }, "resume-failed");
            },
            reload: function () {
                window.location.reload();
            }
        };

        dialog.addEventListener("components-reconnect-state-changed", function (event) {
            const detail = event.detail;
            switch (detail.state) {
                case "show":
                    show("rejoining");
                    break;
                case "retrying":
                    show(detail.currentAttempt > 1 && detail.secondsToNextAttempt > 0 ? "waiting" : "rejoining");
                    break;
                case "failed":
                case "paused":
                case "resume-failed":
                    show(detail.state);
                    break;
                case "hide":
                    hide();
                    break;
                case "rejected":
                    window.location.reload();
                    break;
            }
        });

        dialog.addEventListener("click", function (event) {
            const button = event.target.closest("[data-ms-reconnect]");
            if (button) {
                actions[button.dataset.msReconnect]();
            }
        });

        // Blazor stops trying after a while. A visitor who comes back to the tab then should not have to press anything.
        document.addEventListener("visibilitychange", function () {
            if (current === "failed" && document.visibilityState === "visible") {
                actions.retry();
            }
        });

        // The page behind does nothing without its circuit, so the dialog cannot be dismissed, and Esc must not reach a dialog that is open
        // under it. `closedby` says the same to a browser that knows it; one that closes the dialog anyway has it shown again.
        document.addEventListener("keydown", function (event) {
            if (current !== null && event.key === "Escape") {
                event.preventDefault();
                event.stopPropagation();
            }
        }, true);

        dialog.addEventListener("close", function () {
            if (current !== null) {
                open();
            }
        });

        return {};
    })();

    // Find by id (1.2). `/` and Ctrl+K (Cmd+K) focus the header's box, opening it first when it is the narrow screens' popover; Enter in
    // the box, Escape, and the arrow keys through the results are answered here too, so typing costs no round trip and a key is never
    // routed through the circuit. One document-level listener, registered once at load: it needs no .NET. Like `?` it is ignored where
    // the key is a character being typed (a text field, a textarea, a select, anything contenteditable, an ARIA textbox, the JSON
    // editor) and while a dialog is open.
    window.martenStudio.find = window.martenStudio.find || (function () {
        const hitSelector = ".ms-find-panel a.ms-find-hit";

        function input() {
            return document.getElementById("ms-find-input");
        }

        function popover() {
            return document.getElementById("ms-find-popover");
        }

        function isShown(element) {
            return !!element && element.getClientRects().length > 0;
        }

        function popoverIsOpen(element) {
            try {
                return !!element && element.matches(":popover-open");
            } catch (e) {
                return false;
            }
        }

        function call(ref, method, argument) {
            try {
                const pending = argument === undefined ? ref.invokeMethodAsync(method) : ref.invokeMethodAsync(method, argument);
                if (pending && typeof pending.catch === "function") {
                    pending.catch(function () { });
                }
            } catch (e) {
                // The circuit is gone; there is nothing to tell.
            }
        }

        function focusBox() {
            const field = input();
            if (!field) {
                return false;
            }

            const pop = popover();
            if (pop && !isShown(field) && typeof pop.showPopover === "function" && !popoverIsOpen(pop)) {
                try {
                    pop.showPopover();
                } catch (e) {
                    // A browser without popovers has no collapsed box either.
                }
            }

            if (!isShown(field)) {
                return false;
            }

            field.focus();
            try {
                field.select();
            } catch (e) {
                // A field that cannot select is still focused.
            }

            return true;
        }

        function hits() {
            return Array.prototype.slice.call(document.querySelectorAll(hitSelector));
        }

        function panelOpen() {
            return !!document.querySelector("[data-ms-find-panel], .ms-find-busy, .ms-find-error");
        }

        document.addEventListener("keydown", function (event) {
            if (event.defaultPrevented || event.isComposing || event.altKey) {
                return;
            }

            const slash = event.key === "/" && !event.ctrlKey && !event.metaKey;
            // `code` as well as `key`: on a layout whose letters are not Latin the K key reports another character.
            const chord = (event.key === "k" || event.key === "K" || event.code === "KeyK") && (event.ctrlKey || event.metaKey) && !event.shiftKey;
            if (!slash && !chord) {
                return;
            }

            if (window.martenStudio.isTypingTarget(event.target) || document.querySelector("dialog[open]")) {
                return;
            }

            // In the JSON viewer a row that has focus answers `/` itself (to its search box); Ctrl+K still reaches Find from there.
            if (slash && event.target && typeof event.target.closest === "function" && event.target.closest("[role='tree']")) {
                return;
            }

            if (focusBox()) {
                event.preventDefault();
            }
        });

        // Arrow keys through the results; Escape on a result puts the focus back in the box and closes the panel.
        document.addEventListener("keydown", function (event) {
            const target = event.target;
            const link = target && typeof target.closest === "function" ? target.closest(hitSelector) : null;
            if (!link || event.isComposing || event.ctrlKey || event.metaKey || event.altKey) {
                return;
            }

            const all = hits();
            const at = all.indexOf(link);
            const field = input();

            if (event.key === "ArrowDown") {
                event.preventDefault();
                if (at >= 0 && at < all.length - 1) {
                    all[at + 1].focus();
                }
            } else if (event.key === "ArrowUp") {
                event.preventDefault();
                if (at > 0) {
                    all[at - 1].focus();
                } else if (field) {
                    field.focus();
                }
            } else if (event.key === "Escape" && field) {
                event.preventDefault();
                field.focus();
                if (field.msFindRef) {
                    call(field.msFindRef, "CloseAsync");
                }
            }
        });

        // Following a result inside the narrow screens' popover closes it; the click itself is left alone for the router.
        document.addEventListener("click", function (event) {
            const target = event.target;
            if (target && typeof target.closest === "function" && target.closest(hitSelector)) {
                const pop = popover();
                if (popoverIsOpen(pop) && typeof pop.hidePopover === "function") {
                    try {
                        pop.hidePopover();
                    } catch (e) {
                        // Already closed.
                    }
                }
            }
        });

        return {
            /*
             * Enter in the box sends its live text to the component's [JSInvokable] FindAsync; Escape, while a panel is showing,
             * closes it with CloseAsync and keeps the text and the focus (a second Escape is the browser's own: it closes the
             * popover); ArrowDown moves to the first result. Idempotent per element, like enhanceRunField.
             */
            enhance: function (field, dotNetRef) {
                if (!field || !dotNetRef) {
                    return false;
                }

                field.msFindRef = dotNetRef;
                if (field.msFindHandlers) {
                    return true;
                }

                const onKeyDown = function (event) {
                    if (event.isComposing) {
                        return;
                    }

                    if (event.key === "Enter") {
                        event.preventDefault();
                        call(field.msFindRef, "FindAsync", field.value);
                    } else if (event.key === "Escape" && panelOpen()) {
                        event.preventDefault();
                        call(field.msFindRef, "CloseAsync");
                    } else if (event.key === "ArrowDown") {
                        const first = hits()[0];
                        if (first) {
                            event.preventDefault();
                            first.focus();
                        }
                    }
                };

                field.addEventListener("keydown", onKeyDown);
                field.msFindHandlers = { keydown: onKeyDown };
                return true;
            },

            release: function (field) {
                if (!field || !field.msFindHandlers) {
                    return false;
                }

                field.removeEventListener("keydown", field.msFindHandlers.keydown);
                delete field.msFindHandlers;
                delete field.msFindRef;
                return true;
            },

            /* Closes the narrow screens' popover after the box opened a result by itself. */
            dismiss: function () {
                const pop = popover();
                if (popoverIsOpen(pop) && typeof pop.hidePopover === "function") {
                    try {
                        pop.hidePopover();
                    } catch (e) {
                        // Already closed.
                    }
                }

                return true;
            },

            focus: focusBox
        };
    })();

    // The JSON viewer has one copy menu for every row, so the stylesheet cannot name its anchor the way a
    // MenuButton's own markup does: the anchor is whichever key button asked for the menu last. It is given the
    // name the menu's rule (`.ms-copy-menu:popover-open`) anchors to and taken off the one before, so there is
    // never more than one. A press on a key button gets here before the popover opens, because the capture
    // listener runs ahead of the button's default action.
    const menuAnchorName = "--ms-menu-invoker";
    let menuAnchored = null;

    function anchorMenuTo(element) {
        if (menuAnchored && menuAnchored !== element) {
            menuAnchored.style.removeProperty("anchor-name");
        }

        if (element && element.style) {
            element.style.setProperty("anchor-name", menuAnchorName);
        }

        menuAnchored = element || null;
    }

    // Both document-level click listeners below are registered once however many times this script is evaluated, like everything
    // else here (1.2-A11Y-FU): a second evaluation would otherwise run the key anchoring and the skip link twice per click.
    window.martenStudio.clickHooks = window.martenStudio.clickHooks || (function () {
        document.addEventListener("click", function (event) {
            const key = event.target && event.target.closest ? event.target.closest(".ms-json-key") : null;
            if (key) {
                anchorMenuTo(key);
            }
        }, true);

        // The skip link (1.1). Its href is a bare fragment, and the studio's document has a <base href> at its own root, so the
        // browser would resolve `#ms-main-content` against that base - the studio's front page - and Blazor would navigate there.
        // The click is handled here instead, in the capture phase and before Blazor's own listener sees it: the content region
        // takes focus (it has tabindex="-1" for exactly this) and scrolls into view, and nothing navigates.
        document.addEventListener("click", function (event) {
            const link = event.target && event.target.closest ? event.target.closest("a.ms-skip-link") : null;
            if (!link) {
                return;
            }

            const id = (link.getAttribute("href") || "").replace(/^#/, "");
            const target = id ? document.getElementById(id) : null;

            event.preventDefault();

            if (target) {
                target.focus({ preventScroll: true });
                target.scrollIntoView({ block: "start" });
            }
        }, true);

        return {};
    })();

    // A read-only text box that exists to be copied from (the header's copy-link fallback, 1.2) selects its text when it takes focus,
    // so the visitor's next key is Ctrl+C. Delegated, because the box is added to the page by the circuit long after this script ran,
    // and in the capture phase for the same reason as the click handlers above. Nothing happens to a box without the attribute.
    document.addEventListener("focusin", function (event) {
        const field = event.target;
        if (field && field.tagName === "INPUT" && field.getAttribute("data-ms-select-on-focus") === "true") {
            try {
                field.select();
            } catch (e) {
                // A field that cannot select (a type that does not support it) is still on the page to be selected by hand.
            }
        }
    }, true);

    // JSON toolkit helpers (folded in from the W1 packet). Every C# call site degrades when these
    // are missing (prerender), so each function is defensive and idempotent.
    // A chord that sends a box's text to the server through interop first raises `change` on the box (xvfv). Interop tells the renderer
    // nothing about what the box holds, so the render after it would send the box the text of the moment of the chord, and over a slow
    // connection that arrives after the next keys and erases them. `change` is the event these boxes are bound on: it reaches the server
    // first, with the box's value, and the render then has nothing to send.
    window.martenStudio.commitField = window.martenStudio.commitField || function (field) {
        try {
            field.dispatchEvent(new Event("change", { bubbles: true }));
        }
        catch {
            // A browser without the Event constructor: the chord still carries the text.
        }
    };

    /*
     * A click on the summary of a collapsed JSON row (its preview and its count) opens the row - unless it ended a drag that selected text, which is
     * a copy. The decision is made here, in the capture phase, and not by a question put to the server: the click that ends such a drag is stopped
     * before Blazor's listener hears it, so the server never sees it, and two quick clicks cannot both be answered from a stale state.
     */
    document.addEventListener("click", function (event) {
        const target = event.target;
        if (!target || !target.closest || !target.closest(".ms-json-summary-click")) {
            return;
        }

        const selection = window.getSelection && window.getSelection();
        if (selection && !selection.isCollapsed) {
            event.stopImmediatePropagation();
        }
    }, true);

    window.martenStudio.json = window.martenStudio.json || {
        /*
         * Opens the shared copy menu from the keyboard. A mouse press goes through the row button's
         * `popovertarget` and never reaches this.
         */
        openMenu: function (element) {
            let shown = false;
            try {
                if (element && typeof element.showPopover === "function") {
                    // Opened from the keyboard there is no key button being pressed, so the row that has focus
                    // is what the menu is placed against (see anchorMenuTo).
                    const row = document.activeElement && document.activeElement.closest
                        ? document.activeElement.closest("[role=\"treeitem\"]")
                        : null;
                    if (row) {
                        anchorMenuTo(row.querySelector(".ms-json-key") || row);
                    }

                    element.showPopover();
                    shown = true;
                }
            }
            catch {
                // Already open, or no popover support. Either way the focus move below is still right.
            }

            try {
                // A role="menu" is one tab stop with its own roving tabindex, so opening it has to put
                // DOM focus on the first item; without that the keyboard lands nowhere and the arrow
                // keys have nothing to move.
                const first = element && element.querySelector
                    ? element.querySelector("[role=\"menuitem\"]")
                    : null;
                if (first && typeof first.focus === "function") {
                    first.focus();
                }
            }
            catch {
            }

            return shown;
        },

        /*
         * Moves DOM focus onto one element by id, for the roving tabindex in the copy menu. Focus is a
         * courtesy here: a missing element is an answer, never an exception.
         */
        focusElement: function (elementId) {
            try {
                const element = document.getElementById(elementId);
                if (element && typeof element.focus === "function") {
                    element.focus();
                    return true;
                }
            }
            catch {
            }

            return false;
        },

        /*
         * Stops the page scrolling under the JSON tree's own keys.
         *
         * Razor decides `@onkeydown:preventDefault` when the component renders, so it can only be
         * "always" or "never" - and "always" would swallow Tab and take the tree out of the page's focus
         * order. The real condition is per key and per target, which is a runtime question, so it is
         * answered here: the arrows, Home, End and Space are prevented only when the tree row itself is
         * the thing with focus. A button or an input inside a row keeps every key it needs.
         *
         * Idempotent: calling it twice on the same element attaches nothing twice.
         */
        captureTreeKeys: function (element) {
            if (!element || element.dataset.msTreeKeys === "true") {
                return false;
            }

            const captured = ["ArrowUp", "ArrowDown", "Home", "End", " ", "Spacebar"];

            const onKeyDown = function (event) {
                if (event.ctrlKey || event.altKey || event.metaKey) {
                    return;
                }

                if (captured.indexOf(event.key) < 0) {
                    return;
                }

                const target = event.target;
                if (!target || !target.getAttribute) {
                    return;
                }

                const role = target.getAttribute("role");
                if (role !== "treeitem" && role !== "tree") {
                    return;
                }

                event.preventDefault();
            };

            element.addEventListener("keydown", onKeyDown);
            element.dataset.msTreeKeys = "true";
            element.msTreeKeyHandler = onKeyDown;
            return true;
        },

        releaseTreeKeys: function (element) {
            if (!element || !element.msTreeKeyHandler) {
                return false;
            }

            element.removeEventListener("keydown", element.msTreeKeyHandler);
            delete element.msTreeKeyHandler;
            delete element.dataset.msTreeKeys;
            return true;
        },

        closeMenu: function (element) {
            try {
                if (element && typeof element.hidePopover === "function") {
                    element.hidePopover();
                    return true;
                }
            }
            catch {
            }

            return false;
        },

        /*
         * The textarea's live value. The editor binds on `change`, which has not fired when Ctrl+Enter
         * arrives, so the keyboard save path asks for the value directly rather than saving stale text.
         */
        readValue: function (element) {
            try {
                return element && typeof element.value === "string" ? element.value : null;
            }
            catch {
                return null;
            }
        },

        /*
         * Soft tabs, a gutter that scrolls with the text, and the editor's two shortcuts.
         *
         * The shortcuts live here rather than on a Blazor `@onkeydown` because that handler would send
         * every keystroke over the circuit and re-render the whole editor - gutter included - on the way
         * back. Here nothing crosses the wire until Ctrl+Enter or Esc actually happens, and when it does
         * it carries `textarea.value`, so the save can never be one round trip behind what is on screen.
         *
         * Idempotent: calling it twice on the same textarea attaches nothing twice.
         */
        enhanceTextarea: function (textarea, gutter, dotNetRef) {
            if (!textarea || textarea.dataset.msEnhanced === "true") {
                return false;
            }

            const onKeyDown = function (event) {
                if (event.key === "Enter" && (event.ctrlKey || event.metaKey) && !event.altKey) {
                    event.preventDefault();
                    if (dotNetRef) {
                        try {
                            window.martenStudio.commitField(textarea);
                            dotNetRef.invokeMethodAsync("OnEditorSaveAsync", textarea.value);
                        }
                        catch {
                            // The circuit has gone; the page is already being torn down.
                        }
                    }

                    return;
                }

                if (event.key === "Escape" || event.key === "Esc") {
                    event.preventDefault();
                    if (dotNetRef) {
                        try {
                            window.martenStudio.commitField(textarea);
                            dotNetRef.invokeMethodAsync("OnEditorCancelAsync", textarea.value);
                        }
                        catch {
                        }
                    }

                    return;
                }

                if (event.key !== "Tab" || event.ctrlKey || event.altKey || event.metaKey) {
                    return;
                }

                // Shift+Tab keeps its meaning: it is how a keyboard user leaves the textarea.
                if (event.shiftKey) {
                    return;
                }

                event.preventDefault();
                const start = textarea.selectionStart;
                const end = textarea.selectionEnd;
                const value = textarea.value;
                textarea.value = value.substring(0, start) + "  " + value.substring(end);
                textarea.selectionStart = start + 2;
                textarea.selectionEnd = start + 2;
            };

            const onScroll = function () {
                if (gutter) {
                    gutter.scrollTop = textarea.scrollTop;
                }
            };

            textarea.addEventListener("keydown", onKeyDown);
            textarea.addEventListener("scroll", onScroll);
            textarea.dataset.msEnhanced = "true";
            textarea.msJsonHandlers = { keydown: onKeyDown, scroll: onScroll };
            return true;
        },

        releaseTextarea: function (textarea) {
            if (!textarea || !textarea.msJsonHandlers) {
                return false;
            }

            textarea.removeEventListener("keydown", textarea.msJsonHandlers.keydown);
            textarea.removeEventListener("scroll", textarea.msJsonHandlers.scroll);
            delete textarea.msJsonHandlers;
            delete textarea.dataset.msEnhanced;
            return true;
        }
    };

    // The Query page's editor key handler (folded in from the P6 packet).
    //
    // Why JavaScript at all, when Blazor has @onkeydown: a keydown binding on a textarea sends one round
    // trip per keystroke over the circuit and re-renders the component each time, which turns typing a
    // query into a latency test. This listener runs in the browser and only calls back on the three
    // chords that mean something - and it carries the textarea's live value with it, because the C# side
    // binds on `change`, which has not fired yet when Ctrl+Enter arrives.
    window.martenStudio.query = window.martenStudio.query || {
        /*
         * Attaches the key handler to one editor. Idempotent: a second call on the same textarea attaches
         * nothing and answers false, so a component that re-renders does not end up running a query twice
         * per keypress.
         */
        enhanceEditor: function (textarea, dotNetRef) {
            if (!textarea || !dotNetRef || textarea.dataset.msQueryEnhanced === "true") {
                return false;
            }

            const invoke = function (name, argument) {
                try {
                    const pending = argument === undefined
                        ? dotNetRef.invokeMethodAsync(name)
                        : dotNetRef.invokeMethodAsync(name, argument);

                    if (pending && typeof pending.catch === "function") {
                        // The circuit went away between the keypress and the call; there is nobody to tell.
                        pending.catch(function () { });
                    }
                }
                catch {
                }
            };

            const onKeyDown = function (event) {
                if (event.key === "Enter" && (event.ctrlKey || event.metaKey)) {
                    event.preventDefault();
                    window.martenStudio.commitField(textarea);
                    invoke("RunAsync", textarea.value);
                    return;
                }

                if (event.key === "Escape") {
                    event.preventDefault();
                    invoke("CancelAsync");
                    return;
                }

                if ((event.key === "s" || event.key === "S") && (event.ctrlKey || event.metaKey)) {
                    // Ctrl+S in a browser is Save Page As, which is never what someone means while they
                    // are typing SQL into an editor.
                    event.preventDefault();
                    window.martenStudio.commitField(textarea);
                    invoke("SaveAsync", textarea.value);
                }
            };

            textarea.addEventListener("keydown", onKeyDown);
            textarea.dataset.msQueryEnhanced = "true";
            textarea.msQueryHandlers = { keydown: onKeyDown };

            // A box that grows with its text (UX3-POLISH): the stylesheet does it where the browser sizes a textarea to its content
            // (`field-sizing`); here, on the others, the typed text sizes it, in the browser and with no round trip.
            if (textarea.dataset.msGrows === "true" && !window.martenStudio.query.sizesToContent()) {
                const grow = function () { window.martenStudio.query.autosize(textarea); };
                textarea.addEventListener("input", grow);
                textarea.msQueryHandlers.input = grow;
                grow();
            }

            return true;
        },

        /* Whether the browser sizes a textarea to its text by itself: the stylesheet's growing box relies on it where it does. */
        sizesToContent: function () {
            return typeof CSS !== "undefined" && typeof CSS.supports === "function" && CSS.supports("field-sizing", "content");
        },

        /*
         * The fallback of the growing box: its height is its text's, and the stylesheet's min-height and max-height bound it.
         * Called when the text is typed (in the browser) and after the server set it (an example, a saved query), where the
         * browser sizes by itself it does nothing.
         */
        autosize: function (textarea) {
            if (!textarea || window.martenStudio.query.sizesToContent()) {
                return false;
            }

            textarea.style.height = "auto";
            textarea.style.height = (textarea.scrollHeight + textarea.offsetHeight - textarea.clientHeight) + "px";
            return true;
        },

        /*
         * Ctrl+Enter in a one-line field that sits beside an editor (1.1): the same chord the editor answers, sent to the
         * component's [JSInvokable] method named by `methodName` with the field's live text, because the field binds on
         * `change`, which has not fired when the chord arrives. With `plainEnter`, Enter alone does it too: a field that
         * names something has nothing else for the key to mean. With `escapeMethodName`, Escape calls that one. Idempotent per
         * element, like enhanceEditor.
         */
        enhanceRunField: function (field, dotNetRef, methodName, plainEnter, escapeMethodName) {
            if (!field || !dotNetRef || !methodName || field.dataset.msRunFieldEnhanced === "true") {
                return false;
            }

            const onKeyDown = function (event) {
                // An Enter that ends an input method's composition is part of the typing, and so is an Escape.
                const enter = event.key === "Enter" && (plainEnter || event.ctrlKey || event.metaKey);
                const escape = event.key === "Escape" && !!escapeMethodName;

                if (!event.isComposing && (enter || escape)) {
                    event.preventDefault();

                    try {
                        window.martenStudio.commitField(field);
                        const pending = enter ? dotNetRef.invokeMethodAsync(methodName, field.value) : dotNetRef.invokeMethodAsync(escapeMethodName);

                        if (pending && typeof pending.catch === "function") {
                            pending.catch(function () { });
                        }
                    }
                    catch {
                    }
                }
            };

            field.addEventListener("keydown", onKeyDown);
            field.dataset.msRunFieldEnhanced = "true";
            field.msRunFieldHandlers = { keydown: onKeyDown };
            return true;
        },

        releaseRunField: function (field) {
            if (!field || !field.msRunFieldHandlers) {
                return false;
            }

            field.removeEventListener("keydown", field.msRunFieldHandlers.keydown);
            delete field.msRunFieldHandlers;
            delete field.dataset.msRunFieldEnhanced;
            return true;
        },

        releaseEditor: function (textarea) {
            if (!textarea || !textarea.msQueryHandlers) {
                return false;
            }

            textarea.removeEventListener("keydown", textarea.msQueryHandlers.keydown);

            if (textarea.msQueryHandlers.input) {
                textarea.removeEventListener("input", textarea.msQueryHandlers.input);
            }

            delete textarea.msQueryHandlers;
            delete textarea.dataset.msQueryEnhanced;
            return true;
        },

        /*
         * The Plan page's paste box (UX3-PLAN-VIEW): Ctrl+Enter draws, and the first edit after a refusal is shown says so - both as calls with no
         * text on the wire, because the box is deliberately unbound (a plan can be far past the 32 KB a circuit message carries; it goes over in
         * chunks, sendInChunks). The refusal is the page's alert, and the box says it is showing one with aria-invalid: the edit is reported only
         * while it is, so typing costs no round trip otherwise. Idempotent per element.
         */
        enhancePasteBox: function (textarea, dotNetRef) {
            if (!textarea || !dotNetRef || textarea.dataset.msPasteEnhanced === "true") {
                return false;
            }

            const call = function (name) {
                try {
                    const pending = dotNetRef.invokeMethodAsync(name);

                    if (pending && typeof pending.catch === "function") {
                        pending.catch(function () { });
                    }
                }
                catch {
                }
            };

            const onKeyDown = function (event) {
                if (event.key === "Enter" && (event.ctrlKey || event.metaKey)) {
                    event.preventDefault();
                    call("DrawRequested");
                }
            };

            // Exactly one call per refusal: the flag is set when the edit is reported and re-armed when the server has taken the mark away.
            let reported = false;

            const observer = new MutationObserver(function () {
                if (textarea.getAttribute("aria-invalid") !== "true") {
                    reported = false;
                }
            });
            observer.observe(textarea, { attributes: true, attributeFilter: ["aria-invalid"] });

            const onInput = function () {
                if (textarea.getAttribute("aria-invalid") === "true" && !reported) {
                    reported = true;
                    call("Edited");
                }
            };

            textarea.addEventListener("keydown", onKeyDown);
            textarea.addEventListener("input", onInput);
            textarea.dataset.msPasteEnhanced = "true";
            textarea.msPasteHandlers = { keydown: onKeyDown, input: onInput, observer: observer };
            return true;
        },

        releasePasteBox: function (textarea) {
            if (!textarea || !textarea.msPasteHandlers) {
                return false;
            }

            textarea.removeEventListener("keydown", textarea.msPasteHandlers.keydown);
            textarea.removeEventListener("input", textarea.msPasteHandlers.input);
            textarea.msPasteHandlers.observer.disconnect();
            delete textarea.msPasteHandlers;
            delete textarea.dataset.msPasteEnhanced;
            return true;
        },

        /*
         * The textarea's live value, for the paths that do not come through the key handler.
         */
        readValue: function (textarea) {
            try {
                return textarea && typeof textarea.value === "string" ? textarea.value : null;
            }
            catch {
                return null;
            }
        },

        /*
         * The textarea's value, handed to .NET in chunks (the Plan page's pasted plan). A Blazor Server circuit accepts 32 KB a
         * message by default, a plan of thirty nodes is more than that, and a change event carrying one would end the circuit;
         * the studio must not raise a host's limit, so the text stays in the browser until the visitor asks and goes over as
         * BeginPaste, then PasteChunk for each chunk, in order. Answers the number of characters sent, -1 for text longer
         * than `maxCharacters` (nothing is sent), and 0 when there is nothing or the circuit went away mid-way.
         */
        sendInChunks: async function (textarea, dotNetRef, chunkCharacters, maxCharacters) {
            try {
                const value = textarea && typeof textarea.value === "string" ? textarea.value : "";

                if (value.length > maxCharacters) {
                    return -1;
                }

                if (value.length === 0) {
                    return 0;
                }

                const size = Math.max(1000, chunkCharacters | 0);
                await dotNetRef.invokeMethodAsync("BeginPaste");

                for (let start = 0; start < value.length;) {
                    let end = Math.min(value.length, start + size);

                    // Never cut a surrogate pair in two: a lone half is not text a message can carry.
                    if (end < value.length) {
                        const last = value.charCodeAt(end - 1);

                        if (last >= 0xD800 && last <= 0xDBFF) {
                            end++;
                        }
                    }

                    await dotNetRef.invokeMethodAsync("PasteChunk", value.substring(start, end));
                    start = end;
                }

                return value.length;
            }
            catch {
                return 0;
            }
        }
    };

    // Hands the viewer a file to save. A data: URL fallback is what the caller uses when this is
    // unavailable, so returning false is a valid answer, never an exception.
    window.martenStudio.download = window.martenStudio.download || {
        text: function (fileName, mime, content) {
            try {
                const blob = new Blob([content], { type: mime || "text/plain" });
                const url = URL.createObjectURL(blob);
                const anchor = document.createElement("a");
                anchor.href = url;
                anchor.download = fileName;
                document.body.appendChild(anchor);
                anchor.click();
                document.body.removeChild(anchor);
                setTimeout(function () { URL.revokeObjectURL(url); }, 0);
                return true;
            } catch (e) {
                return false;
            }
        }
    };

    // Beside download.text; additive. A stream from .NET (DotNetStreamReference, sent in chunks over the circuit) saved as a file: for a file
    // too large to pass as one interop argument. Returning false is a valid answer, never an exception.
    if (typeof window.martenStudio.download.stream !== "function") {
        window.martenStudio.download.stream = async function (fileName, mime, streamRef) {
            try {
                const buffer = await streamRef.arrayBuffer();
                const blob = new Blob([buffer], { type: mime || "application/octet-stream" });
                const url = URL.createObjectURL(blob);
                const anchor = document.createElement("a");
                anchor.href = url;
                anchor.download = fileName;
                document.body.appendChild(anchor);
                anchor.click();
                document.body.removeChild(anchor);
                setTimeout(function () { URL.revokeObjectURL(url); }, 0);
                return true;
            } catch (e) {
                return false;
            }
        };
    }

    window.martenStudio.scroll = window.martenStudio.scroll || {};

    if (typeof window.martenStudio.scroll.intoView !== "function") {
        window.martenStudio.scroll.intoView = function (elementId, block) {
            try {
                const element = document.getElementById(elementId);
                if (element) {
                    element.scrollIntoView({ block: block || "nearest" });
                    return true;
                }
            } catch (e) {
                // Nothing to do: scrolling is a courtesy.
            }
            return false;
        };
    }

    /*
     * Brings the first element inside `container` that matches `selector` into view within that container's
     * own scroll box, and moves nothing else - the database browser's rail marks the open table this way.
     * `scrollIntoView` is not used because it scrolls every scrolling ancestor too, the page among them. A
     * container that does not scroll (a phone's rail, which is a plain block), an element that is not drawn
     * (inside a closed <details>), or one already in view is left alone, so a second call changes nothing.
     *
     * As far as is needed and no further - `block: 'nearest'` - with a few pixels to spare, so the entry is
     * not flush with the edge. It used to centre the entry, which scrolled the rail's own top - the SCHEMAS
     * header and "All schemas" - out of view for any table low in the list, even one that would have fitted
     * with the header still showing (UX-7).
     */
    if (typeof window.martenStudio.scroll.revealWithin !== "function") {
        window.martenStudio.scroll.revealWithin = function (container, selector) {
            try {
                if (!container || typeof container.querySelector !== "function") {
                    return false;
                }

                const element = container.querySelector(selector);
                if (!element || element.getClientRects().length === 0 || container.scrollHeight <= container.clientHeight) {
                    return false;
                }

                // The scroll box's own visible area: inside the border, above a horizontal scrollbar.
                const box = container.getBoundingClientRect();
                const top = box.top + container.clientTop;
                const bottom = top + container.clientHeight;
                const item = element.getBoundingClientRect();
                const spare = 8;

                if (item.top >= top && item.bottom <= bottom) {
                    return true;
                }

                if (item.top < top) {
                    container.scrollTop -= (top - item.top) + spare;
                } else {
                    container.scrollTop += (item.bottom - bottom) + spare;
                }

                return true;
            } catch (e) {
                return false;
            }
        };
    }

    // Whether the visitor is using the keyboard, for the page heading's focus ring.
    //
    // `<FocusOnNavigate Selector="h1" />` puts focus on the page's heading after every navigation, which is
    // right for a screen reader, and the stylesheet draws a ring round a heading only for a keyboard focus.
    // But whether a *script's* focus counts as a keyboard one is the browser's guess, and Chromium guesses
    // yes whenever the page has seen no pointer input yet - which is every page opened from the address bar,
    // a bookmark or a reload. So every such page drew a 2 px box round the whole title row for a mouse user.
    // This records what the visitor last actually did - a key, or a pointer - as `data-ms-keyboard` on the
    // document element, and the stylesheet only draws the heading's ring while it is there. A keyboard user
    // who presses Enter on a link still gets the ring on the heading of the page it opened.
    //
    // The state lives here and the attribute is only its reflection, because a navigation inside the studio
    // brings the document element's attributes back in line with the page the server sent - which has none
    // of this - measured: an attribute set on <html> was gone after every link. So an observer on exactly
    // that one attribute puts it back whenever it goes while the visitor is still on the keyboard; it
    // changes nothing when the value is already right, so its own writes do not wake it. Idempotent: the
    // listeners are added once however often the script runs.
    window.martenStudio.inputModality = window.martenStudio.inputModality || (function () {
        const root = document.documentElement;
        const name = "data-ms-keyboard";
        let keyboard = false;

        function reflect() {
            if (keyboard) {
                if (root.getAttribute(name) !== "true") {
                    root.setAttribute(name, "true");
                }
            }
            else if (root.hasAttribute(name)) {
                root.removeAttribute(name);
            }
        }

        document.addEventListener("keydown", function (event) {
            if (event.ctrlKey || event.altKey || event.metaKey) {
                return;
            }

            keyboard = true;
            reflect();
        }, { capture: true, passive: true });

        document.addEventListener("pointerdown", function () {
            keyboard = false;
            reflect();
        }, { capture: true, passive: true });

        if (typeof window.MutationObserver === "function") {
            new window.MutationObserver(reflect).observe(root, { attributes: true, attributeFilter: [name] });
        }

        return {
            /* Whether the visitor's last input was a key - for a caller that needs to know rather than style. */
            isKeyboard: function () {
                return keyboard;
            }
        };
    })();

    // Closes a <details> without drawing it again, for the database browser's rail on a phone: a page it
    // leads to opens with it shut. Blazor cannot say "closed" to an element a visitor opened - it only writes
    // an attribute whose rendered value changed - and re-creating the element to close it took the keyboard
    // focus away with the link that had it. A <details> that is already shut is left alone.
    window.martenStudio.disclosure = window.martenStudio.disclosure || {
        close: function (element) {
            try {
                if (element && element.open === true) {
                    element.open = false;
                    return true;
                }
            }
            catch {
            }

            return false;
        }
    };

    // Whether a <details> is open. Its `toggle` event carries no state, and the browser opens one without being asked (a click, the
    // keyboard, find-in-page showing a match), so a component that remembers the state asks the element when the event arrives.
    if (typeof window.martenStudio.disclosure.isOpen !== "function") {
        window.martenStudio.disclosure.isOpen = function (element) {
            try {
                return !!element && element.open === true;
            }
            catch {
                return false;
            }
        };
    }

    // The edge cue on a table that scrolls sideways (UX-1).
    //
    // The scrolling itself is `overflow-x: auto` in studio.css and needs nothing from here. What
    // does need a script is knowing *whether* a given region can still be scrolled, which is the only
    // thing CSS cannot answer today: `animation-timeline: scroll()` would, and it is Chromium-only. So
    // this writes `data-scroll-start` / `data-scroll-end` on each region and the stylesheet fades the
    // matching edge. With no script at all the tables still scroll; only the cue is missing.
    //
    // It is one document-wide observer rather than one interop registration per table, for two reasons.
    // The first is `.ms-table-wrap`, the documents list's own scroll container, which lives in a
    // component this packet does not own and therefore cannot be asked to register itself - a selector
    // is the only way to reach it. The second is cost: the studio renders up to four scrollable tables
    // on one screen, and a registration each would be four round trips over the circuit per render to
    // learn something the browser already knows. Nothing here talks to .NET, so nothing here can hold a
    // DotNetObjectReference open after a circuit closes.
    window.martenStudio.tableScroll = window.martenStudio.tableScroll || (function () {
        // The database browser's two tab rows are here too: on a phone they are one row that scrolls
        // sideways (UX-6), and the same edge cue is what says there are more tabs past the edge.
        const selector = ".ms-table-scroll, .ms-table-wrap, .ms-db-kind-tabs, .ms-db-object-tabs";

        // region -> the child element observed with it (a table's own width is what changes when rows
        // arrive, and the region's box does not move when it does).
        const tracked = new Map();

        let resizeObserver = null;
        let mutationObserver = null;
        let scanQueued = false;

        function flag(element, name, on) {
            if (on) {
                if (element.getAttribute(name) !== "true") {
                    element.setAttribute(name, "true");
                }
            }
            else if (element.hasAttribute(name)) {
                element.removeAttribute(name);
            }
        }

        function update(region) {
            let slack;
            let offset;
            try {
                slack = region.scrollWidth - region.clientWidth;
                offset = region.scrollLeft;
            }
            catch {
                return;
            }

            // A pixel of tolerance: sub-pixel layout widths make a region that cannot scroll at all
            // report a fraction of slack, and a fraction is not "there is more to see".
            const scrollable = slack > 1;
            flag(region, "data-scroll-start", scrollable && offset > 1);
            flag(region, "data-scroll-end", scrollable && offset < slack - 1);
        }

        function observeChild(region, child) {
            const previous = tracked.get(region);
            if (previous === child) {
                return;
            }

            if (previous && resizeObserver) {
                resizeObserver.unobserve(previous);
            }

            if (child && resizeObserver) {
                resizeObserver.observe(child);
            }

            tracked.set(region, child);
        }

        function scan() {
            scanQueued = false;

            const seen = new Set();
            for (const region of document.querySelectorAll(selector)) {
                seen.add(region);

                if (!tracked.has(region)) {
                    tracked.set(region, null);
                    if (resizeObserver) {
                        resizeObserver.observe(region);
                    }
                }

                observeChild(region, region.firstElementChild || null);
                update(region);
            }

            for (const region of Array.from(tracked.keys())) {
                if (seen.has(region)) {
                    continue;
                }

                const child = tracked.get(region);
                if (resizeObserver) {
                    resizeObserver.unobserve(region);
                    if (child) {
                        resizeObserver.unobserve(child);
                    }
                }

                tracked.delete(region);
            }
        }

        function schedule() {
            if (scanQueued) {
                return;
            }

            scanQueued = true;
            if (typeof window.requestAnimationFrame === "function") {
                window.requestAnimationFrame(scan);
            }
            else {
                window.setTimeout(scan, 0);
            }
        }

        function updateAll() {
            for (const region of tracked.keys()) {
                update(region);
            }
        }

        function onScroll(event) {
            // `scroll` does not bubble, so this listens in the capture phase: one listener for every
            // scrollable region on the page, however many appear and disappear.
            const target = event.target;
            if (target && target.nodeType === 1 && typeof target.matches === "function" && target.matches(selector)) {
                update(target);
            }
        }

        function start() {
            if (typeof window.ResizeObserver === "function") {
                resizeObserver = new window.ResizeObserver(updateAll);
            }

            if (typeof window.MutationObserver === "function") {
                // Blazor applies a render batch as one set of DOM mutations, so this fires once per
                // render rather than once per row. The scan is deferred to the next frame so a batch
                // that adds a table and then fills it is measured once, after the layout it produced.
                mutationObserver = new window.MutationObserver(schedule);
                mutationObserver.observe(document.documentElement, { childList: true, subtree: true });
            }

            document.addEventListener("scroll", onScroll, { capture: true, passive: true });
            window.addEventListener("resize", schedule, { passive: true });
        }

        start();
        schedule();

        return {
            /*
             * Re-measures every scrollable region, for a caller that changed one in a way the observers
             * above cannot see. Nothing needs it today; it is here so that something can ask rather than
             * reaching into the module.
             */
            refresh: schedule
        };
    })();

    // What a visitor opens stays open (martenStudio.remember) is not here: it is js/studio-head.js, which the shell loads in the head so that it restores before the first
    // paint, and it is defined by the time this file runs. It calls martenStudio.workbench.refresh below when a panel opens, once that exists.

    // A workbench's scroll region fills the rest of the window from 1024 px (the stylesheet's UX3-KIT section), and what is "the rest"
    // is a measure only the browser has, in two parts, both written on each scroll region itself (`.ms-workbench-result > .ms-table-scroll`
    // and `.ms-workbench-scroll`): `--ms-workbench-top`, the px from the top of the document to the region, which moves as the page above
    // it changes (a header About opening, a status line wrapping, an error, a notice or a strip standing above the grid in the result
    // zone, the window resizing); and `--ms-workbench-below`, the px from the region's bottom edge to the bottom edge of `.ms-content`
    // (its border box, so the content's bottom padding is in it), which is whatever follows the region (a disclosure, a footer, a pager).
    // The stylesheet's cap is the window less both, so the document does not scroll as well as the region. With one region in a
    // workbench neither measure depends on the region's own height (the top is what is above it, the distance below is what is after
    // it, and `.ms-content` is as tall as its content), so a cap that moves the region cannot move what it was computed from. With
    // two or more, the distance below one contains the heights of the regions after it, so a pass walks the regions of the whole page,
    // whatever workbench each is in, from the last to the first, and takes the heights of the regions after one out of its distance:
    // a region's measures then depend on the regions before it and never on the ones after it, and the passes settle. The rule is per
    // page and not per workbench. A region that takes no room (inside a closed disclosure, or hidden) is neither measured nor counted.
    // The first region takes the window, a later one its floor, and the document may scroll; that is the accepted outcome. Nothing here
    // talks to .NET.
    // The passes: one a frame at most, and a property is written only when its value changed, so a write that moves the layout cannot
    // start a pass that writes again. A pass is asked for by what the browser reports (a box that resized: the zone, the editor, the
    // bar, the content, the region itself, which resizes when its cap moves under it) and by the DOM (a node drawn or taken away
    // inside a workbench, a region re-created by the renderer). A node drawn runs the pass at once, in the observer's microtask and
    // before the frame is painted, so a region the renderer re-creates is measured before anything reads it; a pass a frame has had
    // already waits for the next frame.
    window.martenStudio.workbench = window.martenStudio.workbench || (function () {
        const topProperty = "--ms-workbench-top";
        const belowProperty = "--ms-workbench-below";
        const observed = new Set();

        let resizeObserver = null;
        let pending = 0;
        let passedThisFrame = false;

        function observe(element) {
            if (element && resizeObserver && !observed.has(element)) {
                observed.add(element);
                resizeObserver.observe(element);
            }
        }

        function write(region, name, pixels) {
            const text = pixels + "px";
            if (region.style.getPropertyValue(name) !== text) {
                region.style.setProperty(name, text);
            }
        }

        // Whether a region takes room on the page: a region inside a closed <details> still has a box of its own size, and takes none.
        function takesRoom(region) {
            return typeof region.checkVisibility === "function" ? region.checkVisibility() : region.getClientRects().length > 0;
        }

        function measure() {
            const content = document.querySelector(".ms-content");
            const contentBottom = content ? content.getBoundingClientRect().bottom : null;

            const present = new Set();
            const everyRegion = [];
            for (const bench of document.querySelectorAll("[data-ms-workbench]")) {
                const result = bench.querySelector(":scope > .ms-workbench-result");
                if (!result) {
                    continue;
                }

                // The editor and the bar move the result when they change size; the zone itself changes size when what is in it does (an
                // error above the grid, a region drawn or taken away).
                for (const part of [bench.querySelector(":scope > .ms-workbench-input"), bench.querySelector(":scope > .ms-workbench-bar"), result]) {
                    present.add(part);
                    observe(part);
                }

                const regions = Array.from(result.querySelectorAll(":scope > .ms-table-scroll, .ms-workbench-scroll"));
                for (const region of regions) {
                    // The region itself: it changes size when its cap moves, which is how a change above it that the zone's size does not show
                    // (the region taking back what a block above gave up) still asks for a pass.
                    present.add(region);
                    observe(region);
                    everyRegion.push(region);
                }
            }

            // From the last region of the page to the first, so that what a region is measured against never contains a height that depends
            // on it: the distance below a region has the heights of the regions after it, in any workbench, taken out. A region that takes
            // no room (a closed disclosure, a hidden panel) has no position to measure and no height to give; its next pass is the page
            // changing size when it opens.
            let later = 0;
            for (let index = everyRegion.length - 1; index >= 0; index--) {
                const region = everyRegion[index];
                if (!takesRoom(region)) {
                    continue;
                }

                const box = region.getBoundingClientRect();
                write(region, topProperty, Math.ceil(box.top + window.scrollY));
                if (contentBottom !== null) {
                    write(region, belowProperty, Math.max(0, Math.ceil(contentBottom - box.bottom - later)));
                }

                later += box.height;
            }

            // A banner above the content moves the result without resizing anything else observed, so .ms-main is watched as well; the
            // content's own height is what follows a region, so a disclosure opening below the region is seen here.
            for (const outer of [document.querySelector(".ms-main"), content]) {
                present.add(outer);
                observe(outer);
            }

            for (const element of Array.from(observed)) {
                if (!present.has(element)) {
                    observed.delete(element);
                    if (resizeObserver) {
                        resizeObserver.unobserve(element);
                    }
                }
            }
        }

        function frame(callback) {
            return typeof window.requestAnimationFrame === "function" ? window.requestAnimationFrame(callback) : window.setTimeout(callback, 0);
        }

        function unframe(handle) {
            if (typeof window.cancelAnimationFrame === "function") {
                window.cancelAnimationFrame(handle);
            }
            else {
                window.clearTimeout(handle);
            }
        }

        function run() {
            if (pending) {
                unframe(pending);
                pending = 0;
            }

            measure();

            if (!passedThisFrame) {
                passedThisFrame = true;
                frame(function () { passedThisFrame = false; });
            }
        }

        function schedule() {
            if (pending) {
                return;
            }

            pending = frame(function () {
                pending = 0;
                run();
            });
        }

        function inWorkbench(node) {
            return node && node.nodeType === 1 && typeof node.closest === "function" && node.closest("[data-ms-workbench]") !== null;
        }

        function start() {
            if (typeof window.ResizeObserver === "function") {
                resizeObserver = new window.ResizeObserver(schedule);
            }

            if (typeof window.MutationObserver === "function" && document.body) {
                new window.MutationObserver(function (records) {
                    let drawn = false;
                    let moved = false;
                    scan: for (const record of records) {
                        for (const node of record.addedNodes) {
                            // A workbench drawn, or anything drawn inside one (a region of the result among it): measure again. The way up is
                            // asked first (it is a short walk and covers the node itself), the subtree only for a node outside every workbench,
                            // and the first match ends the scan.
                            if (node.nodeType === 1 && (node.closest("[data-ms-workbench]") !== null || node.querySelector("[data-ms-workbench]") !== null)) {
                                drawn = true;
                                break scan;
                            }
                        }

                        // A node taken away from inside a workbench moves what stands below it.
                        if (record.removedNodes.length > 0 && inWorkbench(record.target)) {
                            moved = true;
                        }
                    }

                    if (drawn && !passedThisFrame) {
                        run();
                    }
                    else if (drawn || moved) {
                        schedule();
                    }
                }).observe(document.body, { childList: true, subtree: true });
            }

            window.addEventListener("resize", schedule, { passive: true });
            schedule();
        }

        start();

        return {
            /* Measures every workbench now (on the next frame), for a caller that moved one in a way the observers cannot see. */
            refresh: schedule
        };
    })();

    // The database browser's row grid (DB-5): a focused row opens in place on Space, which the circuit
    // hears through the row's own @onkeydown. What it cannot do is stop the browser's own Space - scrolling
    // the page by a screen - because Razor decides `@onkeydown:preventDefault` when the component renders,
    // not per key, and preventing every key would take Tab away from the row. So this stops Space and the
    // row-moving keys below and nothing else, and only when the row itself has the focus: a link, a button or a field inside a row
    // keeps every key it had. One capture listener on the document, idempotent like everything here.
    //
    // The same listener moves between rows (issue #205): with a row itself focused and no modifier down, ArrowDown and
    // ArrowUp focus the next and the previous `tr[data-ms-row]` of the same <tbody>, Home and End the first and the last.
    // A row's expanded preview carries no data-ms-row, so it is skipped; there is no wrap, and at an end the key does
    // nothing (the page still does not scroll). With Ctrl, Alt, Meta or Shift down the key is the browser's own. Both grids draw a whole page of rows, so the siblings are all there is.
    //
    // Those four keys are the script's alone, so it also stops them before Blazor's delegated listener sees them: the circuit would
    // otherwise get a message per key for a handler that does nothing with it. The listener is on the document, in the capture phase.
    // Blazor listens on the document in the bubble phase, and every capture listener runs before any bubble one, so this one runs first
    // whatever order the scripts registered in, and stopping the event there keeps it from Blazor. It is a document listener, not a
    // window one, so the other document capture listeners (the input modality, the dialog's focus recovery) still see the key.
    // Space, Enter and every key on a control inside a row still reach Blazor.
    window.martenStudio.rowKeys = window.martenStudio.rowKeys || (function () {
        const moves = ["ArrowDown", "ArrowUp", "Home", "End"];

        document.addEventListener("keydown", function (event) {
            const space = event.key === " " || event.key === "Spacebar";
            if (!space && moves.indexOf(event.key) < 0) {
                return;
            }

            const target = event.target;
            if (!target || target.nodeType !== 1 || typeof target.matches !== "function" || !target.matches("tr[data-ms-row]")) {
                return;
            }

            if (space) {
                event.preventDefault();
                return;
            }

            if (event.ctrlKey || event.altKey || event.metaKey || event.shiftKey) {
                return;
            }

            event.preventDefault();
            event.stopPropagation();

            const body = target.parentElement;
            if (!body) {
                return;
            }

            const rows = Array.prototype.filter.call(body.children, function (child) {
                return child.matches("tr[data-ms-row]");
            });
            const at = rows.indexOf(target);
            const next = event.key === "Home" ? rows[0]
                : event.key === "End" ? rows[rows.length - 1]
                : event.key === "ArrowDown" ? rows[at + 1]
                : event.key === "ArrowUp" ? rows[at - 1]
                : null;

            if (next && next !== target) {
                // Focus without the browser's own scroll (which would centre a row that is off screen), then bring the row in by
                // the least that shows it: nothing for a row already in view, one row's worth for the next one down.
                next.focus({ preventScroll: true });
                next.scrollIntoView({ block: "nearest", inline: "nearest" });
            }
        }, true);

        return {};
    })();

    // The plan page's icicle view (1.0-P3B): a focused frame moves on the arrow keys and selects on Enter or Space, which the circuit
    // hears through the frame's own @onkeydown. What it cannot do is stop the browser's own scrolling under those keys - Razor
    // decides `@onkeydown:preventDefault` when the component renders, not per key, and preventing every key would take Tab away. So
    // this stops the arrows and Space and nothing else, and only when a frame itself has the focus. One listener on the document,
    // idempotent like everything here.
    window.martenStudio.icicleKeys = window.martenStudio.icicleKeys || (function () {
        const captured = ["ArrowUp", "ArrowDown", "ArrowLeft", "ArrowRight", " ", "Spacebar"];

        document.addEventListener("keydown", function (event) {
            if (event.ctrlKey || event.altKey || event.metaKey || captured.indexOf(event.key) < 0) {
                return;
            }

            const target = event.target;
            if (target && target.nodeType === 1 && typeof target.matches === "function" && target.matches(".ms-plan-icicle-frame")) {
                event.preventDefault();
            }
        });

        return {};
    })();

    // The health advisor's "mute in this browser" (H1): one JSON object in localStorage, and nowhere else - not
    // the cookie martenStudio.prefs falls back to, because a mute is nothing the server needs on every request.
    // It is {key, muted} (wave 6): "key" is this browser's random HMAC key as the host's Data Protection protected
    // it, and "muted" the HMAC-SHA256 (lowercase hex) of each mute key under it - never a mute key itself, which can
    // name a tenant or a stream, and never the HMAC key in a form this side could use, because every script on
    // this origin can read localStorage. The keying and hashing are the circuit's (HealthMutes, HealthMuteKeys);
    // this side only keeps what it is handed. Every access is in a try: a private window or blocked storage
    // answers as "nothing muted", and the page is correct either way.
    window.martenStudio.health = window.martenStudio.health || {
        getMuted: function () {
            try {
                return window.localStorage.getItem("ms_health_muted");
            }
            catch {
                return null;
            }
        },
        setMuted: function (json) {
            try {
                window.localStorage.setItem("ms_health_muted", typeof json === "string" ? json : "[]");
            }
            catch {
            }
        }
    };

    // A finding's address ends in its card's fragment (`health?store=x#finding-c08-temp-files`, issue #33), and the
    // browser looks for that element when the document arrives, before the circuit has read the sweep and drawn the
    // cards, so it finds nothing and leaves the page at the top. The page calls this once its report is on screen:
    // it opens whatever <details> holds the card (a muted finding sits in a closed one) or is the card (a finding row, whose
    // summary then takes focus), scrolls the card to the top of
    // the view and marks it with `ms-health-finding-linked` for two seconds, so the eye finds it. Answers whether the
    // card was there, so the page can say when it is not.
    //
    // A promise, not a value: the render batch that draws the cards and this call travel the same connection in order,
    // so the card is normally already in the document, but a call that raced the batch should not be a missing finding.
    // It looks again for a second and a half, on a timer rather than a frame (a background tab throttles frames), and
    // then gives up. Every step is in a try: scrolling and marking are courtesies, and the page is correct without them.
    if (typeof window.martenStudio.health.revealFinding !== "function") {
        let markedCard = null;
        let markTimer = 0;

        const findingCard = function (id) {
            try {
                return typeof id === "string" && id.length > 0 ? document.getElementById(id) : null;
            } catch (e) {
                return null;
            }
        };

        const revealCard = function (card) {
            try {
                for (let details = card.closest("details"); details; details = details.parentElement ? details.parentElement.closest("details") : null) {
                    details.open = true;
                }

                card.scrollIntoView({ block: "start", behavior: "auto" });

                // A finding row is a details: it opens (above) and its summary takes focus, so a keyboard or screen-reader visitor lands where the link said.
                if (card.tagName === "DETAILS") {
                    const summary = card.querySelector(":scope > summary");
                    if (summary) {
                        summary.focus({ preventScroll: true });
                    }
                }

                if (markedCard) {
                    markedCard.classList.remove("ms-health-finding-linked");
                }

                window.clearTimeout(markTimer);
                markedCard = card;
                card.classList.add("ms-health-finding-linked");
                markTimer = window.setTimeout(function () {
                    card.classList.remove("ms-health-finding-linked");
                    if (markedCard === card) {
                        markedCard = null;
                    }
                }, 2000);
            } catch (e) {
                // Nothing to do: the card is on the page, which is what the answer says.
            }

            return true;
        };

        window.martenStudio.health.revealFinding = function (id) {
            return new Promise(function (resolve) {
                const started = Date.now();

                const look = function () {
                    const card = findingCard(id);
                    if (card) {
                        resolve(revealCard(card));
                    } else if (Date.now() - started >= 1500) {
                        resolve(false);
                    } else {
                        window.setTimeout(look, 50);
                    }
                };

                look();
            });
        };
    }
})();
