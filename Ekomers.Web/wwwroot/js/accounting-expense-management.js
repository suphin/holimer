(function () {
    'use strict';
    var root = document.getElementById('expenseManagement');
    if (!root) return;
    var content = document.getElementById('expenseManagementContent');
    var notice = document.getElementById('expensePageNotice');
    var dirty = new Set();
    var busy = false;
    var activeTab = 'summary';
    var storageKey = 'AccountingExpenseManagement:' + window.location.pathname;
    function normalized(value) { return (value || '').toLocaleLowerCase('tr-TR').normalize('NFD').replace(/[\u0300-\u036f]/g, '').replace(/ı/g, 'i'); }
    function forms() { return Array.from(content.querySelectorAll('form[data-expense-form-key]')); }
    function findForm(key) { return forms().find(function (form) { return form.dataset.expenseFormKey === key; }); }
    function remember() {
        try { window.sessionStorage.setItem(storageKey, activeTab); } catch (_) { }
    }
    function markDirty(control) {
        var form = control.form;
        if (form && form.dataset.expenseFormKey && control.type !== 'hidden') dirty.add(form.dataset.expenseFormKey);
    }
    function enhance(panel) {
        var jq = window.jQuery;
        if (!jq || !jq.fn.select2) return;
        panel.querySelectorAll('[data-expense-group-select]').forEach(function (select) {
            if (jq(select).hasClass('select2-hidden-accessible')) return;
            jq(select).select2({ width: '100%', minimumResultsForSearch: 0,
                matcher: function (params, option) {
                    var terms = normalized(params.term).trim().split(/\s+/).filter(Boolean);
                    return terms.every(function (term) { return normalized(option.text).includes(term); }) ? option : null;
                }
            }).on('change.expenseManagement', function () { markDirty(select); });
        });
    }
    function activate(name, updateUrl) {
        var target = content.querySelector('[data-expense-panel="' + name + '"]');
        if (!target) { name = 'summary'; target = content.querySelector('[data-expense-panel="summary"]'); }
        activeTab = name;
        content.querySelectorAll('[data-expense-tab]').forEach(function (button) {
            var selected = button.dataset.expenseTab === name;
            button.classList.toggle('active', selected);
            button.setAttribute('aria-selected', String(selected));
            button.tabIndex = selected ? 0 : -1;
        });
        content.querySelectorAll('[data-expense-panel]').forEach(function (panel) { panel.hidden = panel !== target; });
        enhance(target);
        remember();
        if (updateUrl) {
            var url = new URL(window.location.href); url.hash = 'expense-' + name;
            window.history.replaceState(null, '', url);
        }
    }
    function syncSelection() {
        var boxes = Array.from(content.querySelectorAll('input[name="AccountCodes"]'));
        var visible = boxes.filter(function (box) { return !box.closest('[data-expense-search-row]').hidden; });
        var selected = boxes.filter(function (box) { return box.checked; }).length;
        var count = content.querySelector('[data-expense-selection-count]');
        if (count) count.textContent = selected + ' hesap seçildi';
        var all = content.querySelector('#expenseSelectVisible');
        if (all) {
            var checked = visible.filter(function (box) { return box.checked; }).length;
            all.checked = visible.length > 0 && checked === visible.length;
            all.indeterminate = checked > 0 && checked < visible.length;
        }
    }
    function filter(search) {
        var terms = normalized(search.value).trim().split(/\s+/).filter(Boolean);
        var rows = Array.from(content.querySelectorAll('[data-expense-search-row="' + search.dataset.expenseSearch + '"]'));
        rows.forEach(function (row) { row.hidden = !terms.every(function (term) { return normalized(row.dataset.searchText).includes(term); }); });
        var empty = content.querySelector('[data-expense-search-empty="' + search.dataset.expenseSearch + '"]');
        if (empty) empty.hidden = rows.length === 0 || rows.some(function (row) { return !row.hidden; });
        syncSelection();
    }
    function feedback(form, message, success) {
        if (!form) return;
        var box = form.querySelector('[data-expense-feedback]');
        if (box) { box.hidden = false; box.className = 'expense-form-feedback mt-3 alert ' + (success ? 'alert-success' : 'alert-danger'); box.textContent = message; }
    }
    function notify(message, success, refresh) {
        notice.hidden = false;
        notice.className = 'expense-page-notice alert ' + (success ? 'alert-success' : 'alert-warning');
        notice.querySelector('[data-expense-notice-text]').textContent = message;
        notice.querySelector('[data-expense-refresh]').hidden = !refresh;
    }
    function snapshot(excludeKey) {
        var saved = { tab: activeTab, x: window.scrollX, y: window.scrollY, searches: {}, forms: [], scrolls: {}, focusId: document.activeElement && document.activeElement.id };
        content.querySelectorAll('[data-expense-search]').forEach(function (search) { saved.searches[search.dataset.expenseSearch] = search.value; });
        content.querySelectorAll('[data-expense-scroll]').forEach(function (box) { saved.scrolls[box.dataset.expenseScroll] = { x: box.scrollLeft, y: box.scrollTop }; });
        forms().filter(function (form) { return dirty.has(form.dataset.expenseFormKey) && form.dataset.expenseFormKey !== excludeKey; }).forEach(function (form) {
            var box = form.querySelector('[data-expense-feedback]');
            saved.forms.push({ key: form.dataset.expenseFormKey,
                fields: Array.from(form.elements).filter(function (field) { return field.name && !['hidden', 'submit', 'button'].includes(field.type); }).map(function (field) {
                    return { name: field.name, type: field.type, value: field.value, checked: field.checked };
                }),
                feedback: box && !box.hidden ? { message: box.textContent, success: box.classList.contains('alert-success') } : null
            });
        });
        return saved;
    }
    function restore(saved) {
        saved.forms.forEach(function (formState) {
            var form = findForm(formState.key);
            if (!form) return;
            formState.fields.forEach(function (field) {
                var input = Array.from(form.elements).find(function (control) { return control.name === field.name && control.type === field.type && (!['checkbox', 'radio'].includes(field.type) || control.value === field.value); });
                if (input) { if (['checkbox', 'radio'].includes(field.type)) input.checked = field.checked; else input.value = field.value; }
            });
            if (formState.feedback) feedback(form, formState.feedback.message, formState.feedback.success);
        });
        content.querySelectorAll('[data-expense-search]').forEach(function (search) { search.value = saved.searches[search.dataset.expenseSearch] || ''; filter(search); });
        activate(saved.tab, false);
        content.querySelectorAll('[data-expense-scroll]').forEach(function (box) {
            var position = saved.scrolls[box.dataset.expenseScroll]; if (position) { box.scrollLeft = position.x; box.scrollTop = position.y; }
        });
        var focus = saved.focusId && document.getElementById(saved.focusId);
        if (focus && !focus.closest('[hidden]')) focus.focus({ preventScroll: true });
        window.requestAnimationFrame(function () { window.scrollTo({ left: saved.x, top: saved.y, behavior: 'instant' }); });
    }
    function periodUrl(parameters) {
        var url = new URL(root.dataset.refreshUrl, window.location.href);
        var period = content.querySelector('[data-expense-period]');
        url.searchParams.set('startDate', parameters ? parameters.get('startDate') : period.dataset.startDate);
        url.searchParams.set('endDate', parameters ? parameters.get('endDate') : period.dataset.endDate);
        return url;
    }
    async function refresh(parameters, excludeKey) {
        var url = periodUrl(parameters);
        var response = await window.fetch(url, { credentials: 'same-origin', cache: 'no-store', headers: { 'X-Requested-With': 'XMLHttpRequest', Accept: 'text/html' } });
        if (!response.ok || response.redirected) throw new Error('Güncel görünüm alınamadı. Oturumunuzu ve bağlantınızı kontrol ediniz.');
        var html = await response.text();
        var parsed = new DOMParser().parseFromString(html, 'text/html');
        if (!parsed.querySelector('[data-expense-period]') || !parsed.querySelector('[data-expense-tab]') || parsed.querySelector('script')) throw new Error('Güncel görünüm alınamadı.');
        // Capture just before replacing: users can continue editing OTHER forms while a request runs.
        var state = snapshot(excludeKey);
        var jq = window.jQuery;
        if (jq && jq.fn.select2) content.querySelectorAll('[data-expense-group-select].select2-hidden-accessible').forEach(function (select) { jq(select).off('.expenseManagement').select2('destroy'); });
        content.replaceChildren.apply(content, Array.from(parsed.body.childNodes));
        restore(state);
        if (parameters) {
            var period = content.querySelector('[data-expense-period]');
            url.searchParams.set('startDate', period.dataset.startDate); url.searchParams.set('endDate', period.dataset.endDate);
            url.hash = 'expense-' + activeTab; window.history.replaceState(null, '', url);
        }
    }
    function disableForRequest(form) {
        var controls = Array.from(content.querySelectorAll('button[type="submit"], form[data-expense-save] button:not([type]), form[data-expense-query] button:not([type])'));
        if (form) controls = controls.concat(Array.from(form.elements));
        var previous = Array.from(new Set(controls)).map(function (control) { var value = control.disabled; control.disabled = true; return { control: control, disabled: value }; });
        if (form) form.setAttribute('aria-busy', 'true');
        return function () { previous.forEach(function (item) { item.control.disabled = item.disabled; }); if (form) form.removeAttribute('aria-busy'); };
    }
    root.addEventListener('click', function (event) {
        var tab = event.target.closest('[data-expense-tab]');
        if (tab) { activate(tab.dataset.expenseTab, true); return; }
        if (event.target.closest('[data-expense-dismiss]')) { notice.hidden = true; return; }
        if (event.target.closest('[data-expense-refresh]')) {
            if (busy) return;
            busy = true; var unlock = disableForRequest(null);
            refresh(null, null).then(function () { notify('Görünüm güncellendi.', true, false); }).catch(function (error) { notify(error.message, false, true); }).finally(function () { unlock(); busy = false; });
        }
    });
    root.addEventListener('keydown', function (event) {
        var tab = event.target.closest('[data-expense-tab]');
        if (!tab || !['ArrowLeft', 'ArrowRight', 'Home', 'End'].includes(event.key)) return;
        event.preventDefault();
        var tabs = Array.from(content.querySelectorAll('[data-expense-tab]'));
        var index = tabs.indexOf(tab);
        index = event.key === 'Home' ? 0 : event.key === 'End' ? tabs.length - 1 : (index + (event.key === 'ArrowRight' ? 1 : -1) + tabs.length) % tabs.length;
        activate(tabs[index].dataset.expenseTab, true); tabs[index].focus({ preventScroll: true });
    });
    root.addEventListener('input', function (event) {
        var search = event.target.closest('[data-expense-search]');
        if (search) filter(search); else markDirty(event.target);
    });
    root.addEventListener('change', function (event) {
        if (event.target.id === 'expenseSelectVisible') {
            content.querySelectorAll('input[name="AccountCodes"]').forEach(function (box) { if (!box.closest('[data-expense-search-row]').hidden) box.checked = event.target.checked; });
            var mapping = findForm('mapping'); if (mapping) dirty.add('mapping'); syncSelection();
        } else { markDirty(event.target); if (event.target.name === 'AccountCodes') syncSelection(); }
    });
    root.addEventListener('submit', async function (event) {
        var form = event.target;
        if (!form.matches('form[data-expense-save], form[data-expense-query]')) return;
        event.preventDefault();
        if (busy) return;
        var submitter = event.submitter;
        if (!(submitter && submitter.formNoValidate) && !form.reportValidity()) return;
        var confirmation = (submitter && submitter.dataset.confirm) || form.dataset.confirm;
        if (confirmation && !window.confirm(confirmation)) return;
        var parameters = new FormData(form);
        var key = form.dataset.expenseFormKey;
        var query = form.hasAttribute('data-expense-query');
        var saved = false;
        busy = true;
        var unlock = disableForRequest(form);
        try {
            if (query) {
                await refresh(parameters, key); dirty.delete(key); return;
            }
            var response = await window.fetch((submitter && submitter.hasAttribute('formaction')) ? submitter.formAction : form.action, {
                method: 'POST', body: parameters, credentials: 'same-origin',
                headers: { 'X-Requested-With': 'XMLHttpRequest', Accept: 'application/json' }
            });
            var type = response.headers.get('content-type') || '';
            if (response.redirected || !type.includes('application/json')) throw new Error('İşlem sonucu doğrulanamadı. Oturumunuzu ve bağlantınızı kontrol ediniz; tekrar kaydetmeden önce görünümü yenileyiniz.');
            var result = await response.json();
            if (!response.ok || result.success !== true) throw new Error(result.message || 'İşlem tamamlanamadı. Girdilerinizi kontrol ediniz.');
            saved = true;
            dirty.delete(key);
            try {
                await refresh(null, key);
                feedback(findForm(key), result.message, true);
                notify(result.message, true, false);
            } catch (_) {
                feedback(form, result.message, true);
                notify(result.message + ' Güncel görünüm alınamadı; görünümü yenileyiniz.', true, true);
            }
        } catch (error) {
            var message = error.message || 'İşlem tamamlanamadı. Bağlantınızı kontrol ediniz.';
            if (!saved) { feedback(form, message, false); notify(message, false, false); }
        } finally { unlock(); busy = false; }
    });
    var initial = window.location.hash.replace(/^#expense-/, '');
    if (!/^(summary|groups|accounts|rules|presets)$/.test(initial)) {
        try { initial = window.sessionStorage.getItem(storageKey); } catch (_) { initial = 'summary'; }
    }
    activate(/^(summary|groups|accounts|rules|presets)$/.test(initial) ? initial : 'summary', false);
    syncSelection();
})();
