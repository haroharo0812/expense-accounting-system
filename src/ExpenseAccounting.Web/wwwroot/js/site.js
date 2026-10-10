/*
 * ワークフロー型基幹システム (Web 版) の画面共通の動き。
 * 外部ライブラリは使わない。
 *
 *  ・一覧 (table.grid) : クリックで選択、ダブルクリックで開く、見出しで並べ替え
 *  ・data-grid        : 一覧で選んだ行を送る/開くボタン (WinForms 版の「行を選んでボタン」)
 *  ・data-confirm     : 確認 (WinForms 版の Ui.Confirm)
 *  ・data-prompt      : 理由などの入力 (WinForms 版の CommentForm)
 *  ・data-add-row     : 明細行の追加 (<template> を複製)
 *  ・data-picker      : コード入力 + 候補 (WinForms 版の CodePickerBox)
 */
(function () {
    'use strict';

    /*------------------------------------------------------------
     * 一覧
     *----------------------------------------------------------*/
    function selectRow(tr) {
        var table = tr.closest('table.grid');
        if (!table || !tr.dataset.key) return;
        table.querySelectorAll('tbody tr.selected').forEach(function (r) { r.classList.remove('selected'); });
        tr.classList.add('selected');
        var radio = tr.querySelector('input[type=radio]');
        if (radio) radio.checked = true;
        table.dispatchEvent(new CustomEvent('grid-select', { detail: { key: tr.dataset.key, label: tr.dataset.label || '', row: tr } }));
    }

    function selectedRow(gridId) {
        var table = document.getElementById(gridId);
        if (!table) return null;
        return table.querySelector('tbody tr.selected');
    }

    document.addEventListener('click', function (e) {
        var tr = e.target.closest('table.grid tbody tr');
        if (tr && !e.target.closest('a, button, input:not([type=radio]), select, textarea')) selectRow(tr);

        var th = e.target.closest('table.grid thead th[data-col]');
        if (th) sortBy(th);

        var close = e.target.closest('.flash-close');
        if (close) close.parentElement.remove();
    });

    document.addEventListener('dblclick', function (e) {
        var tr = e.target.closest('table.grid tbody tr');
        if (!tr || !tr.dataset.href) return;
        window.location.href = tr.dataset.href;
    });

    function sortBy(th) {
        var table = th.closest('table');
        var index = Array.prototype.indexOf.call(th.parentElement.children, th);
        var tbody = table.tBodies[0];
        var rows = Array.prototype.slice.call(tbody.rows).filter(function (r) { return !r.classList.contains('empty') && !r.classList.contains('total'); });
        var fixed = Array.prototype.slice.call(tbody.rows).filter(function (r) { return r.classList.contains('total'); });
        var asc = th.dataset.dir !== 'asc';
        table.querySelectorAll('thead th').forEach(function (h) { delete h.dataset.dir; });
        th.dataset.dir = asc ? 'asc' : 'desc';
        rows.sort(function (a, b) {
            var x = a.cells[index] ? a.cells[index].dataset.sort || a.cells[index].textContent : '';
            var y = b.cells[index] ? b.cells[index].dataset.sort || b.cells[index].textContent : '';
            var r = x < y ? -1 : x > y ? 1 : 0;
            return asc ? r : -r;
        });
        rows.concat(fixed).forEach(function (r) { tbody.appendChild(r); });
    }

    /*------------------------------------------------------------
     * 確認・入力・選択が要るボタン
     *----------------------------------------------------------*/
    var promptDialog = document.getElementById('prompt-dialog');

    function askText(opts, done) {
        if (!promptDialog || typeof promptDialog.showModal !== 'function') {
            var v = window.prompt(opts.message || opts.title || '', opts.value || '');
            if (v === null) return;
            if (opts.required && !v.trim()) { alert('入力してください。'); return; }
            done(v);
            return;
        }
        var text = document.getElementById('prompt-text');
        var err = document.getElementById('prompt-error');
        document.getElementById('prompt-title').textContent = opts.title || '入力';
        document.getElementById('prompt-message').textContent = opts.message || '';
        text.value = opts.value || '';
        err.textContent = '';

        var ok = document.getElementById('prompt-ok');
        var cancel = document.getElementById('prompt-cancel');

        function cleanup() {
            ok.removeEventListener('click', onOk);
            cancel.removeEventListener('click', onCancel);
        }
        function onOk(ev) {
            ev.preventDefault();
            if (opts.required && !text.value.trim()) {
                err.textContent = opts.requiredMessage || '入力してください。';
                return;
            }
            cleanup();
            promptDialog.close();
            done(text.value);
        }
        function onCancel() {
            cleanup();
            promptDialog.close();
        }
        ok.addEventListener('click', onOk);
        cancel.addEventListener('click', onCancel);
        promptDialog.showModal();
        text.focus();
    }

    function setHidden(form, name, value) {
        var input = form.querySelector('input[type=hidden][name="' + name + '"][data-auto]');
        if (!input) {
            input = document.createElement('input');
            input.type = 'hidden';
            input.name = name;
            input.dataset.auto = '1';
            form.appendChild(input);
        }
        input.value = value;
    }

    function fill(template, row) {
        if (!template) return template;
        var key = row ? row.dataset.key : '';
        var label = row ? (row.dataset.label || '') : '';
        return template.split('{id}').join(encodeURIComponent(key)).split('{label}').join(label);
    }

    document.addEventListener('click', function (e) {
        var el = e.target.closest('[data-grid], [data-confirm], [data-prompt]');
        if (!el || el.tagName === 'FORM' || el.dataset.passed === '1') return;
        if (el.disabled) return;

        var row = null;
        if (el.dataset.grid) {
            row = selectedRow(el.dataset.grid);
            if (!row) {
                e.preventDefault();
                alert(el.dataset.needSelect || '対象を選択してください。');
                return;
            }
        }

        if (el.dataset.confirm) {
            if (!window.confirm(fill(el.dataset.confirm, row).replace(/\\n/g, '\n'))) {
                e.preventDefault();
                return;
            }
        }

        var form = el.form || (el.getAttribute('form') ? document.getElementById(el.getAttribute('form')) : null) || el.closest('form');

        if (el.dataset.prompt !== undefined && el.dataset.prompt !== null && el.hasAttribute('data-prompt')) {
            e.preventDefault();
            askText({
                title: el.dataset.promptTitle || el.textContent.trim(),
                message: fill(el.dataset.prompt, row).replace(/\\n/g, '\n'),
                required: el.hasAttribute('data-prompt-required'),
                value: el.dataset.promptValue || ''
            }, function (text) {
                if (!form) return;
                if (row) setHidden(form, document.getElementById(el.dataset.grid).dataset.selectName || 'id', row.dataset.key);
                setHidden(form, el.dataset.promptName || 'comment', text);
                submitWith(form, el);
            });
            return;
        }

        if (el.dataset.nav) {
            e.preventDefault();
            window.location.href = fill(el.dataset.nav, row);
            return;
        }

        if (row && form) {
            setHidden(form, document.getElementById(el.dataset.grid).dataset.selectName || 'id', row.dataset.key);
        }
    }, true);

    function submitWith(form, button) {
        button.dataset.passed = '1';
        try {
            if (typeof form.requestSubmit === 'function') form.requestSubmit(button.type === 'submit' ? button : undefined);
            else form.submit();
        } finally {
            setTimeout(function () { delete button.dataset.passed; }, 0);
        }
    }

    document.addEventListener('submit', function (e) {
        var form = e.target;
        if (form.dataset.confirm && !form.dataset.passedConfirm) {
            if (!window.confirm(form.dataset.confirm.replace(/\\n/g, '\n'))) { e.preventDefault(); return; }
        }

        /* 同じ画面への POST には、いまの検索条件 (URL の問い合わせ文字列) を引き継ぐ。
           処理のあと同じ条件の一覧に戻すため (サーバーの ReturnToSelf が使う)。 */
        if ((form.method || '').toLowerCase() !== 'post' || !location.search) return;
        var submitter = e.submitter;
        var target = new URL((submitter && submitter.formAction) || form.action, location.href);
        if (target.pathname.toLowerCase() !== location.pathname.toLowerCase()) return;
        new URLSearchParams(location.search).forEach(function (v, k) {
            if (k.toLowerCase() === 'handler' || target.searchParams.has(k)) return;
            target.searchParams.set(k, v);
        });
        if (submitter && submitter.hasAttribute('formaction')) submitter.formAction = target.href;
        else form.action = target.href;
    });

    /* 値を変えたら送る (年度や会社の切り替えなど) */
    document.addEventListener('change', function (e) {
        var el = e.target;
        if (el.matches('[data-autosubmit]') && el.form) el.form.submit();
    });

    /*------------------------------------------------------------
     * 明細行の追加・削除
     *   <button data-add-row="tpl-id" data-target="tbody-id">
     *   <template id="tpl-id"> の中の __i__ を一意な値に置き換えて足す
     *----------------------------------------------------------*/
    var seq = 0;
    document.addEventListener('click', function (e) {
        var add = e.target.closest('[data-add-row]');
        if (add) {
            e.preventDefault();
            var tpl = document.getElementById(add.dataset.addRow);
            var target = document.getElementById(add.dataset.target);
            if (!tpl || !target) return;
            var max = parseInt(add.dataset.max || '0', 10);
            if (max > 0 && target.querySelectorAll(':scope > tr, :scope > .row').length >= max) {
                alert('これ以上は追加できません (最大 ' + max + ' 行)。');
                return;
            }
            var key = 'n' + Date.now().toString(36) + (seq++);
            var html = tpl.innerHTML.split('__i__').join(key);
            target.insertAdjacentHTML('beforeend', html);
            var last = target.lastElementChild;
            if (last) {
                var first = last.querySelector('input:not([type=hidden]), select, textarea');
                if (first) first.focus();
                last.dispatchEvent(new CustomEvent('row-added', { bubbles: true }));
            }
            return;
        }
        var remove = e.target.closest('.row-remove');
        if (remove) {
            e.preventDefault();
            var row = remove.closest('tr, .row');
            var body = row && row.parentElement;
            if (row) row.remove();
            if (body) body.dispatchEvent(new CustomEvent('row-removed', { bubbles: true }));
        }
    });

    /*------------------------------------------------------------
     * コード入力 + 候補 (datalist)。名称を隣に出す。
     *   <input data-picker list="dl-account" id="x"> <span data-picker-name-for="x">
     *----------------------------------------------------------*/
    function pickerName(input) {
        var list = input.list;
        var out = document.querySelector('[data-picker-name-for="' + input.id + '"]');
        if (!out) return;
        var name = '';
        if (list && input.value) {
            var opt = list.querySelector('option[value="' + CSS.escape(input.value) + '"]');
            if (opt) name = opt.label || opt.textContent;
        }
        out.textContent = input.value && !name ? '(該当なし)' : name;
        out.classList.toggle('text-danger', !!(input.value && !name));
    }
    document.addEventListener('input', function (e) { if (e.target.matches('input[data-picker]')) pickerName(e.target); });
    document.addEventListener('change', function (e) { if (e.target.matches('input[data-picker]')) pickerName(e.target); });
    document.querySelectorAll('input[data-picker]').forEach(pickerName);

    /*------------------------------------------------------------
     * 数値の入力欄 : 桁区切りを付けて見せ、送るときは外す
     *   <input class="money" ...>
     *----------------------------------------------------------*/
    function plain(v) { return (v || '').replace(/[,\s円]/g, '').replace(/^△/, '-'); }
    function withComma(v) {
        var s = plain(v);
        if (s === '' || s === '-' || isNaN(Number(s))) return v;
        var parts = s.split('.');
        parts[0] = parts[0].replace(/\B(?=(\d{3})+(?!\d))/g, ',');
        return parts.join('.');
    }
    document.addEventListener('focusin', function (e) { if (e.target.matches('input.money')) e.target.value = plain(e.target.value); });
    document.addEventListener('focusout', function (e) { if (e.target.matches('input.money')) e.target.value = withComma(e.target.value); });
    document.addEventListener('submit', function (e) {
        e.target.querySelectorAll('input.money').forEach(function (i) { i.value = plain(i.value); });
    }, true);
    document.querySelectorAll('input.money').forEach(function (i) { i.value = withComma(i.value); });

    /*------------------------------------------------------------
     * 左メニュー (WinForms 版の SideNav と同じ動き)
     *   見出しを押すと区分を折りたたむ / ☰ でアイコンだけの細い表示
     *   どちらもこのブラウザに覚えておく (localStorage)
     *----------------------------------------------------------*/
    function loadCollapsed() {
        try { return JSON.parse(localStorage.getItem('ks.collapsed') || '[]'); } catch (e) { return []; }
    }
    function saveCollapsed(list) {
        try { localStorage.setItem('ks.collapsed', JSON.stringify(list)); } catch (e) { /* 保存できなくても動く */ }
    }

    var collapsed = loadCollapsed();
    document.querySelectorAll('.ks-group').forEach(function (g) {
        // 選んでいる画面の区分は閉じない (WinForms 版と同じ)
        if (collapsed.indexOf(g.dataset.group) >= 0 && !g.querySelector('.ks-item.selected')) g.classList.add('collapsed');
    });
    document.addEventListener('click', function (e) {
        var head = e.target.closest('[data-ks-group]');
        if (head) {
            var g = head.closest('.ks-group');
            g.classList.toggle('collapsed');
            var id = head.dataset.ksGroup;
            var list = loadCollapsed().filter(function (x) { return x !== id; });
            if (g.classList.contains('collapsed')) list.push(id);
            saveCollapsed(list);
            return;
        }
        if (e.target.closest('[data-ks-compact]')) {
            var on = document.documentElement.classList.toggle('ks-compact');
            try { localStorage.setItem('ks.compact', on ? '1' : '0'); } catch (ex) { /* 同上 */ }
        }
    });
    var current = document.querySelector('.ks-item.selected');
    if (current && current.scrollIntoView) current.scrollIntoView({ block: 'nearest' });

    /* 画面の部品から使えるように */
    window.kikan = {
        selectRow: selectRow,
        selectedRow: selectedRow,
        askText: askText,
        plain: plain,
        withComma: withComma,
        num: function (v) { var n = Number(plain(String(v === undefined || v === null ? '' : v))); return isNaN(n) ? 0 : n; },
        yen: function (n) { n = Math.round(n); return n < 0 ? '△' + Math.abs(n).toLocaleString('ja-JP') : n.toLocaleString('ja-JP'); }
    };
})();
