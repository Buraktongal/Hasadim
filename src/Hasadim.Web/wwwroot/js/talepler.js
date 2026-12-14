'use strict';

// Talepler: alım talepleri, nakliye ilanları ve açık artırmalar (liste, yayımlama, detay ve teklif).
(() => {
    const api = window.HasadimApi, trust = window.HasadimTrust;
    const $ = s => document.querySelector(s);
    const page = document.body.dataset.page;
    const params = new URLSearchParams(location.search);
    const node = (tag, text, cls) => { const n = document.createElement(tag); if (text !== undefined) n.textContent = text; if (cls) n.className = cls; return n; };
    const button = (text, cls, fn) => { const b = node('button', text, cls); b.type = 'button'; b.onclick = fn; return b; };
    const number = v => new Intl.NumberFormat('tr-TR', { maximumFractionDigits: 2 }).format(v);
    const money = v => new Intl.NumberFormat('tr-TR', { style: 'currency', currency: 'TRY', minimumFractionDigits: Number.isInteger(v) ? 0 : 2 }).format(v);
    const utc = v => new Date(/(?:Z|[+-]\d{2}:\d{2})$/i.test(v) ? v : v + 'Z');
    const KINDS = ['alim', 'nakliye', 'artirma'];
    const BUY = 0, FREIGHT = 1, AUCTION = 2;
    const KIND_NAMES = ['Alım talebi', 'Nakliye', 'Açık artırma'];
    const STATES = ['Açık', 'Tamamlandı', 'İptal edildi', 'Süresi doldu'];
    const BID_STATES = ['Yanıt bekliyor', 'Kabul edildi', 'Reddedildi', 'Geri çekildi', 'Geçildi'];
    let user = null, toastTimer;
    const toast = text => { const t = $('#toast'); t.textContent = text; t.hidden = false; clearTimeout(toastTimer); toastTimer = setTimeout(() => { t.hidden = true; }, 5000); };
    const status = text => { const s = $('#centerStatus'); s.textContent = text; s.hidden = !text; };
    const isOpen = x => x.status === 0 && utc(x.endsAt) > new Date();

    function remaining(x) {
        if (!isOpen(x)) return x.status === 0 ? 'Sonuçlanıyor' : STATES[x.status];
        const minutes = Math.max(1, Math.ceil((utc(x.endsAt) - Date.now()) / 60000));
        if (minutes < 60) return minutes + ' dakika kaldı';
        if (minutes < 1440) return Math.floor(minutes / 60) + ' saat kaldı';
        return Math.floor(minutes / 1440) + ' gün kaldı';
    }
    const place = x => x.kind === FREIGHT ? x.il + ' / ' + x.ilce + ' → ' + x.varisIl + ' / ' + x.varisIlce : x.il + ' / ' + x.ilce;

    function facts(x) {
        const root = node('dl', undefined, 'offer-facts');
        const add = (label, value, cls) => { const d = node('div', undefined, cls); d.append(node('dt', label), node('dd', value)); root.append(d); };
        if (x.kind === AUCTION) add(x.topBid ? 'En yüksek teklif' : 'Başlangıç fiyatı', money(x.topBid || x.fiyat), 'offer-amount');
        else if (x.fiyat) add(x.kind === BUY ? 'Hedef fiyat' : 'Hedef ücret', money(x.fiyat) + (x.kind === BUY ? ' / ' + x.birim : ''), 'offer-amount');
        add('Miktar', number(x.miktar) + ' ' + x.birim);
        if (x.kind === BUY && x.kalan !== x.miktar) add('Kalan', number(Math.max(0, x.kalan)) + ' ' + x.birim);
        if (x.kind === AUCTION) add('En az artış', money(x.minArtis));
        add(x.kind === FREIGHT ? 'Güzergâh' : 'Konum', place(x));
        if (x.tarih) add(x.kind === FREIGHT ? 'Yükleme tarihi' : 'İstenen tarih', new Intl.DateTimeFormat('tr-TR', { dateStyle: 'medium' }).format(new Date(x.tarih)));
        add('Teklif sayısı', String(x.bidCount));
        add('Süre', remaining(x));
        return root;
    }

    // ---------- Liste ----------
    function card(x) {
        const c = node('article', undefined, 'center-card trade-card');
        const head = node('div', undefined, 'center-card-head');
        const link = node('a', x.title, 'center-title');
        link.href = '/html/talep.html?id=' + encodeURIComponent(x.id);
        link.setAttribute('translate', 'no');
        head.append(link, node('span', isOpen(x) ? KIND_NAMES[x.kind] : remaining(x), 'state-pill state-' + (isOpen(x) ? 1 : 3)));
        c.append(head, trust.person(x.ownerId, x.ownerName, x.ownerVerified, x.ownerRating, x.ownerReviewCount), facts(x));
        return c;
    }

    async function list() {
        const box = { benim: 'mine', tekliflerim: 'bids' }[params.get('kutu')];
        const kind = Math.max(0, KINDS.indexOf(params.get('tur')));
        const current = box ? params.get('kutu') : KINDS[kind];
        for (const a of document.querySelectorAll('[data-tab]')) if (a.dataset.tab === current) a.setAttribute('aria-current', 'page');
        const filters = $('#tradeFilters');
        filters.hidden = Boolean(box);
        const freight = !box && kind === FREIGHT;
        if (freight) {
            document.title = 'Nakliye — Hasadım';
            $('#tradeTitle').textContent = 'Nakliye';
            $('#tradeIntro').textContent = 'Nakliyeciysen güzergâhına uygun yükü bul ve teklif ver. Yükün varsa yayımla, fiyatlar sana gelsin.';
            $('#newTrade').textContent = 'Yük ilanı ver';
            $('#fromLabel').textContent = 'Nereden';
            window.setBreadcrumbs?.([{ label: 'Ana sayfa', href: '/' }, { label: 'Nakliye' }]);
        }
        let pageNo = 1;
        async function load(append = false) {
            status(append ? '' : 'Yükleniyor…');
            const q = new URLSearchParams({ page: pageNo });
            if (box) q.set('box', box);
            else { q.set('kind', kind); for (const [k, v] of new FormData(filters)) if (v) q.set(k, v); }
            try {
                const data = await api('/api/talepler?' + q);
                const root = $('#tradeList');
                if (!append) root.replaceChildren();
                status('');
                if (!data.items.length && !append) {
                    const empty = node('div', undefined, 'empty');
                    if (freight) empty.append(node('strong', 'Bu güzergâhta şu an yük yok'), node('p', 'İlleri değiştir veya kendi yükünü yayımla. Profilinde faaliyetini “Nakliyeci” seçersen ilindeki yeni yükler sana bildirilir.'));
                    else empty.append(node('strong', box === 'bids' ? 'Henüz bir talebe teklif vermedin' : box ? 'Henüz talep yayımlamadın' : 'Şu an açık kayıt yok'),
                        node('p', box === 'bids' ? 'Açık taleplere göz at, ürününe uygun olana teklif ver.' : 'Yeni bir talep yayımla, teklifler sana gelsin.'));
                    root.append(empty);
                }
                root.append(...data.items.map(card));
                $('#centerMore').hidden = data.page * data.pageSize >= data.total;
            } catch (e) {
                if (e.status === 401) { location.href = api.loginUrl(); return; }
                status(e.message);
            }
        }
        $('#centerMore').onclick = () => { pageNo++; void load(true); };
        if (!box) {
            if (kind === FREIGHT) filters.elements.urun.closest('label').hidden = true;
            else for (const c of window.HasadimCatalog.categories.filter(c => c.id !== 'Arazi')) {
                const group = node('optgroup'); group.label = c.name;
                for (const p of c.products) { const o = node('option', p); o.value = p; group.append(o); }
                filters.elements.urun.append(group);
            }
            for (const city of (await getLocationData()).map(x => x.name))
                for (const select of [filters.elements.il, filters.elements.varisIl]) { const o = node('option', city); o.value = city; select.append(o); }
            for (const el of filters.querySelectorAll('[data-freight]')) el.hidden = !freight;
            $('#swapRoute').onclick = () => {
                const f = filters.elements;
                [f.il.value, f.varisIl.value] = [f.varisIl.value, f.il.value];
                // Özel seçim kutuları görünen metni bu olayla yeniler; liste de aynı olayla yüklenir.
                f.il.dispatchEvent(new Event('change', { bubbles: true }));
                f.varisIl.dispatchEvent(new Event('change', { bubbles: true }));
            };
            filters.onchange = () => { pageNo = 1; void load(); };
        }
        $('#newTrade').onclick = () => user ? editor(kind) : (location.href = api.loginUrl());
        await load();
        // İlandaki "Nakliye bul" düğmesi formu dolu açar.
        if (params.get('yeni') === '1' && !box) {
            if (user) editor(kind, Object.fromEntries(['yuk', 'miktar', 'birim', 'il', 'ilce'].map(k => [k, params.get(k) || ''])));
            else location.href = api.loginUrl();
        }
    }

    // ---------- Yayımlama ----------
    function editor(initial, preset = {}) {
        const dialog = $('#tradeDialog'), form = $('#tradeForm'), f = form.elements;
        form.reset();
        form.querySelector('.form-error').textContent = '';
        const fill = (select, values, first) => select.replaceChildren(...[['', first], ...values].map(([value, label]) => { const o = node('option', label); o.value = value; return o; }));
        const categories = window.HasadimCatalog.categories.filter(c => c.id !== 'Arazi');
        fill(f.kategori, categories.map(c => [c.id, c.name]), 'Kategori seç');
        const products = () => fill(f.urun, (categories.find(c => c.id === f.kategori.value)?.products || []).map(p => [p, p]), 'Ürün seç');
        f.kategori.onchange = products; products();
        const apply = () => {
            const kind = Number(form.elements.kind.value);
            for (const el of form.querySelectorAll('[data-for]')) {
                const on = el.dataset.for.split(' ').includes(String(kind));
                el.hidden = !on;
                for (const input of el.querySelectorAll('input, select')) { input.disabled = !on; }
            }
            f.fiyat.required = kind === AUCTION;
            $('#tradePriceLabel').textContent = ['Hedef birim fiyat (TL, isteğe bağlı)', 'Hedef toplam ücret (TL, isteğe bağlı)', 'Başlangıç fiyatı (toplam TL)'][kind];
            $('#tradeHint').textContent = ['Aradığın ürünü yaz; o ürünü satanlara bildirim gider, teklifler sana gelir.',
                'Yükünü ve güzergâhı yaz; taşıyıcılar toplam ücret teklif eder.',
                'Ürünün tamamı tek parça satılır. Süre dolunca en yüksek teklif kazanır; teklif geldikten sonra iptal edilemez.'][kind];
            f.gun.max = kind === AUCTION ? 14 : 30;
            f.birim.value = kind === FREIGHT ? 'ton' : 'kg';
        };
        for (const r of form.querySelectorAll('[name=kind]')) { r.checked = Number(r.value) === initial; r.onchange = apply; }
        apply();
        if (preset.yuk) f.yuk.value = preset.yuk.slice(0, 100);
        if (Number(preset.miktar) > 0) f.miktar.value = preset.miktar;
        if (['kg', 'ton', 'balya'].includes(preset.birim)) f.birim.value = preset.birim;
        void Promise.all([window.setupLocationSelectors(form, preset.il || '', preset.ilce || ''), window.setupLocationSelectors(form, '', '', 'varisIl', 'varisIlce')])
            .then(() => { if (Number(form.elements.kind.value) !== FREIGHT) { f.varisIl.disabled = true; f.varisIlce.disabled = true; } })
            .catch(e => { form.querySelector('.form-error').textContent = e.message; });
        form.onsubmit = async e => {
            e.preventDefault();
            const send = form.querySelector('[type=submit]'), error = form.querySelector('.form-error');
            if (send.disabled) return;
            send.disabled = true; error.textContent = '';
            const d = new FormData(form), text = k => String(d.get(k) || '').trim() || null, num = k => d.get(k) ? Number(d.get(k)) : null;
            const kind = Number(d.get('kind'));
            try {
                const r = await api('/api/talepler', 'POST', {
                    kind, kategori: text('kategori'), urun: (kind === FREIGHT ? text('yuk') : text('urun')) || '', cesit: text('cesit'), miktar: num('miktar') || 0, birim: text('birim'),
                    fiyat: num('fiyat'), minArtis: num('minArtis'), il: text('il') || '', ilce: text('ilce') || '', varisIl: text('varisIl'), varisIlce: text('varisIlce'),
                    tarih: text('tarih'), aciklama: text('aciklama'), gun: num('gun') || 7
                });
                location.href = '/html/talep.html?id=' + r.id;
            } catch (x) { error.textContent = x.message; send.disabled = false; }
        };
        for (const b of dialog.querySelectorAll('[data-close]')) b.onclick = () => dialog.close();
        dialog.showModal();
    }

    // ---------- Detay ----------
    const id = params.get('id');
    async function detail() {
        const x = await api('/api/talepler/' + encodeURIComponent(id));
        document.title = x.title + ' — Hasadım';
        window.setBreadcrumbs?.([{ label: 'Ana sayfa', href: '/' }, { label: x.kind === FREIGHT ? 'Nakliye' : 'Talepler', href: '/html/talepler.html?tur=' + KINDS[x.kind] }, { label: x.kind === FREIGHT ? 'Yük ilanı' : KIND_NAMES[x.kind] }]);
        const root = $('#tradeDetail');
        const main = node('section', undefined, 'center-card trade-main');
        const title = node('h1', x.title); title.setAttribute('translate', 'no');
        main.append(node('p', KIND_NAMES[x.kind], 'eyebrow'), title, trust.person(x.ownerId, x.ownerName, x.ownerVerified, x.ownerRating, x.ownerReviewCount), facts(x));
        if (x.hidden) main.append(node('p', 'Yönetim tarafından gizlendi', 'form-error'));
        if (x.aciklama) { const p = node('p', x.aciklama, 'trade-text'); p.setAttribute('translate', 'no'); main.append(p); }
        const actions = node('div', undefined, 'actions');
        if (x.isMine && isOpen(x) && !(x.kind === AUCTION && x.bidCount)) actions.append(button('Talebi kapat', 'secondary', () => run('/kapat', 'Talep yayından kalkacak, bekleyen teklifler reddedilecek.', 'Talep kapatılsın mı?', 'Kapat')));
        if (user?.isAdmin) actions.append(button(x.hidden ? 'Tekrar göster (yönetici)' : 'Gizle (yönetici)', 'danger', async () => {
            try { toast((await api('/api/admin/talepler/' + id + '/visibility?hidden=' + !x.hidden, 'POST')).mesaj); await refresh(); } catch (e) { toast(e.message); }
        }));
        if (actions.children.length) main.append(actions);
        const side = node('section', undefined, 'trade-side');
        if (isOpen(x) && !x.isMine && !x.hidden) side.append(bidForm(x));
        if (x.bids.length || x.isMine) side.append(bids(x));
        root.replaceChildren(main, side);
        status('');
        return x;
    }

    async function run(path, message, title, okText) {
        if (!await window.HasadimConfirm(message, { title, okText, danger: okText !== 'Kabul et' })) return;
        try { toast((await api('/api/talepler/' + id + path, 'POST'))?.mesaj || 'Tamam'); await refresh(); } catch (e) { toast(e.message); }
    }

    function bidForm(x) {
        const form = node('form', undefined, 'center-card trade-bid');
        form.append(node('h2', 'Teklif ver'));
        if (!user) { const a = node('a', 'Teklif vermek için giriş yap', 'primary'); a.href = api.loginUrl(); form.append(a); return form; }
        if (x.bids.some(b => b.status === 0)) {
            form.append(node('p', x.kind === AUCTION ? 'En yüksek teklif senin. Geçilirsen bildirim alırsın.' : 'Teklifin yanıt bekliyor.'));
            return form;
        }
        const field = (label, name, attrs) => { const l = node('label', label), i = node('input'); Object.assign(i, { name, type: 'number', step: '0.01', min: '0.01', required: true, inputMode: 'decimal' }, attrs); l.append(i); form.append(l); return i; };
        const least = x.topBid ? x.topBid + x.minArtis : x.fiyat;
        const amount = field([`Fiyatın (TL / ${x.birim})`, 'Toplam ücretin (TL)', 'Teklifin (toplam TL)'][x.kind], 'amount', x.kind === AUCTION ? { min: String(least), value: String(least) } : {});
        const quantity = x.kind === BUY ? field('Verebileceğin miktar (' + x.birim + ')', 'quantity', { max: String(x.kalan) }) : null;
        const note = node('textarea'); note.rows = 3; note.maxLength = 500; note.placeholder = ['Kalite, hasat tarihi, teslim şekli…', 'Araç tipi, yükleme günü…', 'Teslim alma, ödeme şekli…'][x.kind];
        const noteLabel = node('label', 'Not (isteğe bağlı)'); noteLabel.append(note);
        const error = node('p', '', 'form-error'); error.setAttribute('role', 'alert');
        const send = node('button', 'Teklifi gönder', 'primary'); send.type = 'submit';
        form.append(noteLabel, node('small', x.kind === AUCTION
            ? 'Açık artırmada teklif geri çekilemez. Kazanırsan telefon numaralarınız birbirinizle paylaşılır.'
            : 'Teklifin kabul edilirse telefon numaralarınız birbirinizle paylaşılır.', 'muted'), error, send);
        form.onsubmit = async e => {
            e.preventDefault();
            if (send.disabled) return;
            if (x.kind === AUCTION && !await window.HasadimConfirm(money(Number(amount.value)) + ' teklif veriyorsun. Geri çekemezsin.', { title: 'Teklif onaylansın mı?', okText: 'Teklif ver' })) return;
            send.disabled = true; error.textContent = '';
            try {
                toast((await api('/api/talepler/' + id + '/teklif', 'POST', { amount: Number(amount.value), quantity: quantity ? Number(quantity.value) : null, note: note.value.trim() || null })).mesaj);
                await refresh();
            } catch (x2) { error.textContent = x2.message; send.disabled = false; }
        };
        return form;
    }

    function bids(x) {
        const root = node('div', undefined, 'center-list');
        root.append(node('h2', x.isMine ? 'Gelen teklifler' : 'Verdiğin teklifler'));
        if (!x.bids.length) root.append(node('p', 'Henüz teklif gelmedi.', 'muted'));
        for (const b of x.bids) {
            const c = node('article', undefined, 'center-card');
            const head = node('div', undefined, 'center-card-head');
            head.append(x.isMine ? trust.person(b.bidderId, b.bidderName, b.bidderVerified, b.bidderRating) : node('strong', 'Teklifin'),
                node('span', x.kind === AUCTION && b.status === 0 ? 'En yüksek' : BID_STATES[b.status], 'state-pill state-' + (b.status === 4 ? 3 : b.status)));
            const line = money(b.amount) + (x.kind === BUY ? ' / ' + x.birim : '') + (b.quantity ? ' · ' + number(b.quantity) + ' ' + x.birim + ' · ' + money(b.amount * b.quantity) : '');
            c.append(head, node('p', line, 'trade-amount'));
            if (b.note) { const p = node('p', '“' + b.note + '”', 'offer-note'); p.setAttribute('translate', 'no'); c.append(p); }
            const actions = node('div', undefined, 'actions');
            if (b.phone) { const call = node('a', 'Ara: ' + b.phone, 'primary'); call.href = 'tel:' + b.phone.replace(/[^0-9+]/g, ''); actions.append(call); }
            if (b.status === 1 && !b.reviewed) actions.append(button('Değerlendir', 'secondary', () => trust.review(b.id, x.isMine ? b.bidderName : x.ownerName, m => { toast(m); void refresh(); })));
            if (b.status === 0 && isOpen(x) && x.kind !== AUCTION) {
                if (x.isMine) actions.append(
                    button('Kabul et', 'primary', () => run('/teklif/' + b.id + '/kabul', 'Teklif kabul edilecek ve telefon numaralarınız birbirinizle paylaşılacak.', 'Teklif kabul edilsin mi?', 'Kabul et')),
                    button('Reddet', 'secondary', () => run('/teklif/' + b.id + '/ret', 'Teklif reddedilecek ve sahibine bildirilecek.', 'Teklif reddedilsin mi?', 'Reddet')));
                else actions.append(button('Teklifi geri çek', 'secondary', () => run('/teklif/' + b.id + '/geri-cek', 'Teklifin geri çekilecek.', 'Teklif geri çekilsin mi?', 'Geri çek')));
            }
            if (actions.children.length) c.append(actions);
            root.append(c);
        }
        return root;
    }

    let timer;
    async function refresh() {
        clearTimeout(timer);
        let x = null;
        try { x = await detail(); } catch (e) { status(e.message); if (e.status === 404) return; }
        // Açık artırma canlı izlenir; yazmakta olan kullanıcının formu bozulmaz.
        if (x && x.kind !== AUCTION || x && !isOpen(x) && x.status !== 0) return;
        const again = () => { timer = setTimeout(() => {
            const typing = document.querySelector('.trade-bid')?.contains(document.activeElement) || document.querySelector('dialog[open]');
            if (document.hidden || typing) again(); else void refresh();
        }, 15000); };
        again();
    }

    const run0 = (async () => {
        await window.layoutReady?.catch(() => { });
        try { user = await api('/api/account/me'); } catch { user = null; }
        if (page === 'trade') { if (/^[0-9a-f-]{36}$/i.test(id || '')) await refresh(); else status('Talep bağlantısı geçersiz.'); }
        else await list();
    })().catch(e => status(e.message));
    window.HasadimLoading?.track?.(run0);
})();
