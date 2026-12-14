'use strict';

// Hal fiyatları: Türkiye geneli (Ticaret Bakanlığı) veya İzmir hali (CC BY 4.0).
(() => {
    const api = window.HasadimApi;
    const $ = s => document.querySelector(s);
    const node = (tag, text, cls) => { const n = document.createElement(tag); if (text !== undefined) n.textContent = text; if (cls) n.className = cls; return n; };
    const money = v => new Intl.NumberFormat('tr-TR', { style: 'currency', currency: 'TRY', minimumFractionDigits: 2 }).format(v);
    const day = v => new Intl.DateTimeFormat('tr-TR', { day: 'numeric', month: 'long', year: 'numeric' }).format(new Date(v));
    const fold = t => t.toLocaleLowerCase('tr-TR').replace(/[çğıöşü]/g, c => ({ ç: 'c', ğ: 'g', ı: 'i', ö: 'o', ş: 's', ü: 'u' })[c]);
    const source = new URLSearchParams(location.search).get('kaynak') === 'izmir' ? 'izmir' : 'turkiye';
    const amount = v => new Intl.NumberFormat('tr-TR', { maximumFractionDigits: 0 }).format(v);
    let items = [];

    function render() {
        const q = fold($('#halSearch').value.trim());
        const rows = items.filter(x => !q || fold(x.name).includes(q) || fold(x.urun || '').includes(q));
        $('#halRows').replaceChildren(...rows.map(x => {
            const tr = node('tr');
            const name = node('td'); name.dataset.label = 'Ürün';
            if (x.urun) { const a = node('a', x.name); a.href = '/?meyveTuru=' + encodeURIComponent(x.urun); a.title = 'Bu ürünün ilanlarını aç'; name.append(a); } else name.textContent = x.name;
            const cell = (label, text, cls) => { const td = node('td', text, cls); td.dataset.label = label; return td; };
            const diff = x.oncekiOrtalama ? Math.round((x.avgPrice - x.oncekiOrtalama) / x.oncekiOrtalama * 1000) / 10 : 0;
            tr.append(name, ...(source === 'izmir' ? [cell('En düşük', money(x.minPrice)), cell('En yüksek', money(x.maxPrice))] : [cell('Satılan', amount(x.hacim) + ' ' + x.birim)]), cell('Ortalama', money(x.avgPrice) + ' / ' + x.birim, 'hal-avg'),
                cell('Değişim', diff ? (diff > 0 ? '▲ %' : '▼ %') + new Intl.NumberFormat('tr-TR').format(Math.abs(diff)) : '—', diff > 0 ? 'hal-up' : diff < 0 ? 'hal-down' : 'muted'));
            return tr;
        }));
        $('#halEmpty').hidden = rows.length > 0;
    }

    const run = (async () => {
        for (const a of document.querySelectorAll('[data-source]')) if (a.dataset.source === source) a.setAttribute('aria-current', 'page');
        for (const p of document.querySelectorAll('[data-note]')) p.hidden = p.dataset.note !== source;
        $('#halHead').append(...['Ürün', ...(source === 'izmir' ? ['En düşük', 'En yüksek'] : ['Satılan']), 'Ortalama', 'Değişim'].map(x => { const th = node('th', x); th.scope = 'col'; return th; }));
        const data = await api('/api/hal-fiyatlari?kaynak=' + source);
        items = data.items;
        if (!data.tarih) { $('#centerStatus').textContent = 'Hal fiyatları henüz alınamadı. Daha sonra tekrar bak.'; return; }
        $('#centerStatus').hidden = true;
        $('#halDate').textContent = 'Bülten tarihi: ' + day(data.tarih);
        $('#halPanel').hidden = false;
        $('#halSearch').value = (new URLSearchParams(location.search).get('urun') || '').slice(0, 60);
        $('#halSearch').oninput = render;
        render();
    })().catch(e => { $('#centerStatus').textContent = e.message; });
    window.HasadimLoading?.track?.(run);
})();
