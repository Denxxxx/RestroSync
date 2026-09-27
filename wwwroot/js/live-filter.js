/* RestroSync — shared client-side UI helpers (Owner area).
 *
 * 1) Live table filtering — search box + dropdown filters that narrow a table's rows
 *    as you type, with no page reload. Opt in with markup only:
 *
 *      <div data-live-filter data-target="#my-table">      <- toolbar wrapper
 *          <input data-live-search />                      <- free-text over data-search
 *          <input data-live-search data-live-delay="300" /> <- optional: only filter once
 *                                                             typing pauses for 300 ms
 *          <select data-live-field="role">…</select>       <- matches row[data-role]
 *          <button type="button" data-live-clear>Clear</button>
 *          <span data-live-count></span>                   <- filled with "shown of total"
 *      </div>
 *      <table id="my-table">
 *          <tbody>
 *              <tr data-live-row data-search="Tim Test tim@test.com" data-role="Cashier">…</tr>
 *              <tr data-live-empty class="hidden"><td colspan="5">No matches</td></tr>
 *          </tbody>
 *      </table>
 *
 *    A `data-live-field="x"` control is compared against the row's `data-x` attribute
 *    (empty value = "no filter"), so every filter is ANDed together.
 *
 * 2) Pagination - add a `[data-live-pager]` element to the same card as the toolbar
 *    (see Areas/Manager/Views/Shared/_TablePager.cshtml) with an optional
 *    `data-live-page-size`. Filtering runs FIRST and paging second, so the pager always
 *    reflects the current search/filters and shows "page X of Y". Rows that belong to a
 *    data row but are not filterable themselves (expandable detail rows) must carry
 *    `data-live-row-extra` so they hide and come back with their parent row. The pager
 *    stays hidden while everything fits on one page, unless the filter root (or the pager
 *    element itself) carries `data-live-pager-always="true"` — then the strip stays
 *    visible with its "Showing a–b of c" label and disabled Prev/Next, which keeps the
 *    control discoverable on short lists.
 *
 * 3) Password confirmation - add `data-password` to the password input and
 *    `data-password-confirm` to the confirmation input of the same <form>. The form
 *    cannot be submitted while the two differ, and an optional element carrying
 *    `data-password-error` is toggled (hidden class) to show the message.
 *
 * 4) Inline validation messages - add `data-validate` to a <form> and every editable field
 *    in it gets a message span underneath: "This field is required." for a blank required
 *    field, and the browser's own wording for a bad value (e.g. a booking date in the past).
 *    The messages appear when a submission is attempted with invalid fields, or once the
 *    cashier leaves a blank/invalid field, and they clear the moment the value becomes valid.
 *    When the automatic spot (directly after the field) would land inside a flex row, put the
 *    span where you want it yourself with `<span data-field-error="fieldName"></span>`.
 *
 * 5) Email availability - add `data-email-check` to an email input of a form that also carries
 *    `data-validate`, plus `data-email-check-url` pointing at the endpoint that owns the test.
 *    The address is asked of the server and a taken one is reported in the same message span and
 *    BLOCKS the submit, so the message shows before the form is posted instead of after a reload.
 *    `data-email-check-exclude="<userId>"` ignores one account (the edit dialog has to ignore the
 *    member's own address, otherwise saving them unchanged would look like a duplicate).
 *
 * 6) Guest details - add `data-name-only` to a name box and `data-phone-only` to a phone box of a
 *    form that also carries `data-validate`. A name may only use letters, spaces, hyphens and
 *    apostrophes (a blank one is fine unless the input is `required`); a phone box keeps digits
 *    only, at most 11 of them, and the field is allowed to stay empty. Both write their verdict into
 *    the same message span the rest of the validator uses, and block the submit.
 *
 * The native browser bubble is deliberately suppressed for `[data-validate]` forms: the same rule is
 * already spelled out in the message span under the field, and a bubble pinned to the top of the page
 * ("Please select an item in the list.") told the cashier nothing about which box to fix.
 *
 * All features are opt-in, so loading this file everywhere is harmless.
 */
(function () {
    'use strict';

    /* ------------------------------------------------------------- live filtering */
    // 1 .. 4 5 [6] 7 8 .. 20 - keeps the button strip compact for long lists.
    function pageNumbers(current, count) {
        var pages = [];
        var i;

        if (count <= 7) {
            for (i = 1; i <= count; i++) pages.push(i);
            return pages;
        }

        var from = Math.max(2, current - 1);
        var to = Math.min(count - 1, current + 1);

        pages.push(1);
        if (from > 2) pages.push(null);
        for (i = from; i <= to; i++) pages.push(i);
        if (to < count - 1) pages.push(null);
        pages.push(count);

        return pages;
    }

    function initLiveFilter(root) {
        var table = root.getAttribute('data-target')
            ? document.querySelector(root.getAttribute('data-target'))
            : null;

        if (!table) {
            var scope = root.parentElement;
            table = scope ? scope.querySelector('table') : null;
        }
        if (!table) return;

        var rows = Array.prototype.slice.call(table.querySelectorAll('[data-live-row]'));
        var search = root.querySelector('[data-live-search]');
        var fields = Array.prototype.slice.call(root.querySelectorAll('[data-live-field]'));
        var emptyRow = table.querySelector('[data-live-empty]');
        var counter = root.querySelector('[data-live-count]');
        var clear = root.querySelector('[data-live-clear]');

        // Optional pager: same card as the toolbar (or inside it, or anywhere on the page).
        var pager = root.querySelector('[data-live-pager]')
            || (root.parentElement ? root.parentElement.querySelector('[data-live-pager]') : null)
            || document.querySelector('[data-live-pager]');
        var pageSize = pager ? parseInt(pager.getAttribute('data-live-page-size'), 10) || 10 : 0;
        // A pinned pager stays visible even when every row fits on a single page.
        var pagerAlwaysVisible = pager !== null
            && (root.getAttribute('data-live-pager-always') === 'true'
                || pager.getAttribute('data-live-pager-always') === 'true');
        var currentPage = 1;
        var pageCount = 1;

        var setText = function (selector, value) {
            var el = pager ? pager.querySelector(selector) : null;
            if (el) el.textContent = value;
        };

        /**
         * Rows that belong to a data row without being filterable themselves - the
         * expandable batch / purchase-line detail rows. They sit between this row and the
         * next [data-live-row] and must be hidden and restored together with their parent
         * (otherwise an expanded panel would float under a row the filter just removed).
         */
        function extrasOf(row) {
            var extras = [];
            var node = row.nextElementSibling;
            while (node && !node.hasAttribute('data-live-row')) {
                if (node.hasAttribute('data-live-row-extra')) extras.push(node);
                node = node.nextElementSibling;
            }
            return extras;
        }

        function matches(row, term) {
            if (term && (row.getAttribute('data-search') || '').toLowerCase().indexOf(term) === -1) {
                return false;
            }

            for (var i = 0; i < fields.length; i++) {
                var wanted = fields[i].value;
                if (!wanted) continue;
                var actual = row.getAttribute('data-' + fields[i].getAttribute('data-live-field')) || '';
                if (actual !== wanted) return false;
            }

            return true;
        }

        function renderPager(start, end, total) {
            if (!pager) return;

            // Keep the labels truthful even while the pager itself is hidden, so no stale
            // "page 2" text survives a filter that shrinks the list to a single page.
            setText('[data-live-row-start]', total === 0 ? 0 : start + 1);
            setText('[data-live-row-end]', end);
            setText('[data-live-row-total]', total);
            setText('[data-live-page-label]', currentPage);
            setText('[data-live-page-total]', pageCount);

            // Nothing to page through - stay out of the way (unless the pager is pinned open).
            if (pageCount <= 1 && !pagerAlwaysVisible) {
                pager.classList.add('hidden');
                pager.classList.remove('flex');
                return;
            }

            pager.classList.remove('hidden');
            pager.classList.add('flex');

            var prev = pager.querySelector('[data-live-prev]');
            var next = pager.querySelector('[data-live-next]');
            if (prev) prev.disabled = currentPage <= 1;
            if (next) next.disabled = currentPage >= pageCount;

            var host = pager.querySelector('[data-live-pages]');
            if (!host) return;

            host.innerHTML = '';

            var normal = pager.querySelector('[data-live-page-template]');
            var active = pager.querySelector('[data-live-page-active-template]');
            var gap = pager.querySelector('[data-live-page-gap-template]');

            pageNumbers(currentPage, pageCount).forEach(function (number) {
                if (number === null) {
                    if (gap) host.appendChild(gap.content.firstElementChild.cloneNode(true));
                    return;
                }

                var source = number === currentPage && active ? active : normal;
                if (!source) return;

                var button = source.content.firstElementChild.cloneNode(true);
                button.textContent = number;
                button.setAttribute('data-page', number);
                host.appendChild(button);
            });
        }

        function apply(resetPage) {
            if (resetPage) currentPage = 1;

            var term = search ? search.value.trim().toLowerCase() : '';
            var matched = [];
            rows.forEach(function (row) {
                if (matches(row, term)) matched.push(row);
            });

            var total = matched.length;
            pageCount = pageSize > 0 ? Math.max(1, Math.ceil(total / pageSize)) : 1;
            if (currentPage > pageCount) currentPage = pageCount;

            var start = pageSize > 0 ? (currentPage - 1) * pageSize : 0;
            var end = pageSize > 0 ? Math.min(start + pageSize, total) : total;

            rows.forEach(function (row) {
                var index = matched.indexOf(row);
                var visible = index >= start && index < end;

                row.classList.toggle('hidden', !visible);

                extrasOf(row).forEach(function (extra) {
                    if (!visible) {
                        // Remember whether the user had the panel open so reopening it is
                        // not lost when a filter or page change hides the row.
                        if (!extra.classList.contains('hidden')) {
                            extra.setAttribute('data-live-open', '1');
                        }
                        extra.classList.add('hidden');
                    } else if (extra.getAttribute('data-live-open') === '1') {
                        extra.classList.remove('hidden');
                    }
                });
            });

            // Never show the "no matches" row when the table itself has no data rows —
            // the server-rendered empty state already covers that case.
            if (emptyRow) emptyRow.classList.toggle('hidden', total !== 0 || rows.length === 0);
            if (counter) counter.textContent = total + ' of ' + rows.length;

            renderPager(start, end, total);
        }

        if (pager) {
            pager.addEventListener('click', function (e) {
                var el = e.target;

                if (el.closest('[data-live-prev]')) {
                    if (currentPage > 1) { currentPage--; apply(false); }
                    return;
                }

                if (el.closest('[data-live-next]')) {
                    if (currentPage < pageCount) { currentPage++; apply(false); }
                    return;
                }

                var button = el.closest('[data-live-page-button]');
                if (button) {
                    var target = parseInt(button.getAttribute('data-page'), 10);
                    if (target && target !== currentPage) { currentPage = target; apply(false); }
                }
            });
        }

        if (search) {
            // data-live-delay="300" waits for a pause in typing before filtering; without it the
            // list narrows on every keystroke (the default everywhere else).
            var delay = parseInt(search.getAttribute('data-live-delay') || '', 10) || 0;
            var timer = null;

            search.addEventListener('input', function () {
                if (delay <= 0) { apply(true); return; }

                window.clearTimeout(timer);
                timer = window.setTimeout(function () { apply(true); }, delay);
            });
        }
        fields.forEach(function (field) { field.addEventListener('change', function () { apply(true); }); });

        if (clear) {
            clear.addEventListener('click', function () {
                if (search) search.value = '';
                fields.forEach(function (field) { field.value = ''; });
                apply(true);
                if (search) search.focus();
            });
        }

        apply(true);
    }

    /* -------------------------------------------------------- inline validation */
    // Message spans under the fields of a [data-validate] form. Native constraint validation
    // does the work (required / min / max / step / type); this only surfaces it where the
    // cashier is looking instead of in a browser bubble at the top of the page.
    // Checkboxes/radios are skipped (a group would need one shared message). File inputs ARE
    // validated, which is what gives the profile-photo form its "This field is required." span.
    var SKIP_TYPES = ['hidden', 'submit', 'button', 'reset', 'image', 'radio', 'checkbox'];
    var REQUIRED = 'This field is required.';

    function initFieldValidation(form) {
        var explicit = {};
        Array.prototype.forEach.call(form.querySelectorAll('[data-field-error]'), function (node) {
            var key = node.getAttribute('data-field-error');
            if (key) explicit[key] = node;
        });

        var fields = Array.prototype.slice.call(form.querySelectorAll('input, select, textarea'))
            .filter(function (field) {
                if (!field.name || field.disabled || field.readOnly) return false;
                return SKIP_TYPES.indexOf((field.getAttribute('type') || '').toLowerCase()) === -1;
            });

        fields.forEach(function (field) {
            var node = explicit[field.name];

            if (!node) {
                node = document.createElement('p');
                node.className = 'mt-1 hidden text-xs font-medium text-rose-600 dark:text-rose-400';
                field.insertAdjacentElement('afterend', node);
            }

            node.setAttribute('data-field-error-node', field.name);
            node.classList.add('hidden');
        });

        function nodeFor(field) {
            return form.querySelector('[data-field-error-node="' + field.name + '"]');
        }

        // A field only earns a message once the user has engaged with it. A pristine field that merely
        // loses focus — opening a dialog moves the focus around — must not be accused of being blank
        // before anything has been typed, and a message left behind by a previous visit must not
        // greet the next one.
        var touched = {};
        var attempted = false;

        function paint(field) {
            var node = nodeFor(field);
            if (!node) return;

            var message = field.validity.valid
                ? ''
                : field.validity.valueMissing
                    ? REQUIRED
                    : (field.validationMessage || 'Please check this field.');

            if (message === REQUIRED && !attempted && !touched[field.name]) {
                message = '';
            }

            // A page script may have written its own note here (e.g. "cash received is short").
            if (node.hasAttribute('data-field-error-custom')) {
                return;
            }

            node.textContent = message;
            node.classList.toggle('hidden', !message);
        }

        /** Wipes every message in the form — dialogs call this as they open. */
        function clear() {
            fields.forEach(function (field) {
                var node = nodeFor(field);
                if (!node) return;
                node.removeAttribute('data-field-error-custom');
                node.textContent = '';
                node.classList.add('hidden');
            });
        }

        fields.forEach(function (field) {
            ['invalid', 'blur', 'input', 'change'].forEach(function (name) {
                field.addEventListener(name, function (event) {
                    if (name === 'input' || name === 'change') touched[field.name] = true;
                    if (name === 'invalid') {
                        attempted = true;
                        // Cancel the event so the browser does NOT pop its own tooltip. Submission is
                        // still blocked - the message span below the field is what the user should read.
                        if (event) event.preventDefault();
                    }
                    paint(field);
                });
            });
        });

        form.addEventListener('submit', function () {
            attempted = true;
            fields.forEach(function (field) { paint(field); });
        });

        // Cancelling a dialog resets its fields; the messages have to go with them.
        form.addEventListener('reset', function () {
            window.setTimeout(function () {
                attempted = false;
                touched = {};
                clear();
            }, 0);
        });

        // Escape hatch for rules the browser cannot express: report them under the same field.
        form.rsFieldError = function (field, message) {
            var node = nodeFor(field);
            if (!node) return;

            if (message) {
                node.setAttribute('data-field-error-custom', '1');
            } else {
                node.removeAttribute('data-field-error-custom');
            }

            node.textContent = message || '';
            node.classList.toggle('hidden', !message);
        };

        // Re-run the built-in rule for one field (after a page script cleared its own message).
        form.rsFieldRepaint = function (field) {
            paint(field);
        };

        // Clear every message in the form — a dialog calls this as it opens, so a verdict from the
        // last visit (or from the focus jump into the dialog) does not survive into the next one.
        form.rsFieldClear = clear;
    }

    /* -------------------------------------------------------------- guest details */
    // A name is letters (any language) plus the punctuation real names use; a phone number is exactly
    // 11 digits and always optional. The server enforces the same rules (Services/ContactPolicy.cs) —
    // these listeners only save the cashier a round trip.
    var NAME_ONLY = /^[\p{L}][\p{L}\p{M} .'\u2019\-]*$/u;
    var NAME_RULE = 'A name can only use letters, spaces, hyphens and apostrophes \u2014 '
        + 'no numbers or special characters.';
    var PHONE_RULE = 'A phone number must be exactly 11 digits \u2014 numbers only.';
    var PHONE_DIGITS = 11;

    function initContactRules(form) {
        Array.prototype.forEach.call(form.querySelectorAll('[data-name-only]'), function (field) {
            var check = function () {
                var value = (field.value || '').trim();
                // Blank is fine here - "required" is the validator's business, not this rule's.
                field.setCustomValidity(!value || NAME_ONLY.test(value) ? '' : NAME_RULE);
            };

            ['input', 'change', 'blur'].forEach(function (name) { field.addEventListener(name, check); });

            // Judge the value already in the box too, so a pre-filled (or autofilled) bad name is
            // refused on the first submit as well.
            check();
        });

        Array.prototype.forEach.call(form.querySelectorAll('[data-phone-only]'), function (field) {
            var judge = function () {
                var digits = (field.value || '').replace(/\D+/g, '');
                field.setCustomValidity(digits.length === 0 || digits.length === PHONE_DIGITS ? '' : PHONE_RULE);
            };

            field.addEventListener('input', function () {
                // Numbers only, and never more than 11 of them: pasting "0917-123 4567" just works.
                var digits = (field.value || '').replace(/\D+/g, '').slice(0, PHONE_DIGITS);
                if (digits !== field.value) field.value = digits;
                judge();
            });

            field.addEventListener('blur', judge);

            judge();
        });
    }

    /* ---------------------------------------------------------- password matching */
    function initPasswordMatch(form) {
        var password = form.querySelector('[data-password]');
        var confirm = form.querySelector('[data-password-confirm]');
        if (!password || !confirm) return;

        var error = form.querySelector('[data-password-error]');
        var message = "Passwords don't match.";
        var showing = false;   // is the shared message span currently showing ours?

        function check() {
            var mismatch = confirm.value.length > 0 && password.value !== confirm.value;
            confirm.setCustomValidity(mismatch ? message : '');
            if (error) error.classList.toggle('hidden', !mismatch);

            // The field's own message span paints BEFORE this listener runs (it was registered
            // first), so without this it keeps the previous keystroke's verdict — "Passwords don't
            // match" stays on screen even after the two boxes do match.
            if (typeof form.rsFieldError !== 'function') return;

            if (mismatch) {
                form.rsFieldError(confirm, message);
                showing = true;
            } else if (showing) {
                form.rsFieldError(confirm, '');
                showing = false;
            }
        }

        password.addEventListener('input', check);
        confirm.addEventListener('input', check);

        // form.reset() (used when a dialog is cancelled) clears the message too.
        form.addEventListener('reset', function () { window.setTimeout(check, 0); });

        check();
    }

    /* --------------------------------------------------- email availability */
    /**
     * Reports whether the email typed into a field is already taken, using the same message span as
     * the built-in rules.
     *
     * The uniqueness rule lives on the server (one account per email address across every
     * organisation), so this cannot be a browser rule - it has to ask. Because of that it also has
     * to hold the submit: `setCustomValidity` only blocks a form that is ALREADY marked invalid, so
     * a click straight after typing would otherwise post before the answer comes back. That is the
     * whole point of the feature, so a pending submit is paused, checked, and then continued.
     */
    function initEmailCheck(input) {
        var form = input.form;
        if (!form || typeof form.rsFieldError !== 'function') return;

        var url = input.getAttribute('data-email-check-url');
        if (!url) return;

        var message = input.getAttribute('data-email-check-message') || 'That email already has an account.';
        var freeFor = null;   // the exact value the server last confirmed as free
        var sequence = 0;     // drops the answer to a question that has since been replaced
        var timer = null;

        function value() {
            return (input.value || '').trim();
        }

        function needsCheck() {
            var current = value();
            return current.length > 0
                && !input.validity.typeMismatch
                && current.toLowerCase() !== (freeFor || '').toLowerCase();
        }

        function apply(isFree, checked) {
            if (isFree) {
                freeFor = checked;
                input.setCustomValidity('');
                form.rsFieldError(input, '');
                form.rsFieldRepaint(input);
            } else {
                freeFor = null;
                input.setCustomValidity(message);
                form.rsFieldError(input, message);
            }
        }

        function ask(done) {
            var current = value();
            var exclude = input.getAttribute('data-email-check-exclude') || '';
            var mine = ++sequence;
            var query = url + (url.indexOf('?') === -1 ? '?' : '&') + 'email=' + encodeURIComponent(current)
                + (exclude ? '&excludeUserId=' + encodeURIComponent(exclude) : '');

            fetch(query, { headers: { Accept: 'application/json' } })
                .then(function (response) { return response.ok ? response.json() : null; })
                .then(function (data) {
                    if (mine !== sequence) return;
                    var isFree = !data || data.available !== false;
                    apply(isFree, current);
                    if (done) done(isFree);
                })
                .catch(function () {
                    if (mine !== sequence) return;
                    // A network hiccup must never block a legitimate add; the server still decides.
                    apply(true, current);
                    if (done) done(true);
                });
        }

        function schedule() {
            if (timer) window.clearTimeout(timer);

            if (!needsCheck()) {
                apply(true, value());
                return;
            }

            timer = window.setTimeout(function () { ask(null); }, 300);
        }

        input.addEventListener('blur', schedule);
        input.addEventListener('change', schedule);

        form.addEventListener('submit', function (event) {
            if (!needsCheck()) return;

            event.preventDefault();
            if (form.getAttribute('data-email-check-pending') === '1') return;

            form.setAttribute('data-email-check-pending', '1');
            ask(function (isFree) {
                form.removeAttribute('data-email-check-pending');
                if (!isFree) return;   // the message is up; the field stays on screen
                if (typeof form.requestSubmit === 'function') form.requestSubmit();
                else form.submit();
            });
        });

        // Cancelling a dialog resets its fields - the old verdict must not survive that. Deliberately
        // no repaint: the box is blank now, and repainting would stamp "This field is required." on it
        // before the next person has typed anything.
        form.addEventListener('reset', function () {
            window.setTimeout(function () {
                sequence++;
                freeFor = null;
                input.setCustomValidity('');
                form.rsFieldError(input, '');
            }, 0);
        });
    }

    function boot() {
        Array.prototype.forEach.call(document.querySelectorAll('[data-live-filter]'), initLiveFilter);

        // The guest-detail rules are registered BEFORE the field validator on purpose: the validator
        // paints each field's message as its own listener runs, so the rule has to have set
        // customValidity by the time that happens (listeners fire in registration order).
        var forms = Array.prototype.slice.call(document.querySelectorAll('form[data-validate]'));
        forms.forEach(initContactRules);
        forms.forEach(initFieldValidation);

        Array.prototype.forEach.call(document.querySelectorAll('[data-email-check]'), initEmailCheck);
        Array.prototype.forEach.call(document.querySelectorAll('[data-password-confirm]'), function (field) {
            if (field.form) initPasswordMatch(field.form);
        });
    }

    if (document.readyState === 'loading') {
        document.addEventListener('DOMContentLoaded', boot);
    } else {
        boot();
    }
})();
