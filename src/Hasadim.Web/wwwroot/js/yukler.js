'use strict';

// Ana sayfadaki "Taşınacak yükler" şeridi: son nakliye ilanları. Yüklenemezse şerit yalnızca düğmeleriyle kalır.
(() => {
    const root = document.querySelector('#loadList');
    if (!root || !window.HasadimApi) return;
    const node = (tag, text, cls) => { const n = document.createElement(tag); if (text !== undefined) n.textContent = text; if (cls) n.className = cls; return n; };
    const number = v => new Intl.NumberFormat('tr-TR', { maximumFractionDigits: 2 }).format(v);

    window.HasadimApi('/api/talepler?kind=1').then(data => {
        if (!data.items.length) return;
        root.replaceChildren(...data.items.slice(0, 6).map(x => {
            const a = node('a', undefined, 'load-card');
            a.href = '/html/talep.html?id=' + encodeURIComponent(x.id);
            const route = node('strong', x.il + ' → ' + x.varisIl), cargo = node('span', number(x.miktar) + ' ' + x.birim + ' ' + x.urun);
            for (const n of [route, cargo]) n.setAttribute('translate', 'no');
            a.append(route, cargo);
            if (x.tarih) a.append(node('small', 'Yükleme: ' + new Intl.DateTimeFormat('tr-TR', { day: 'numeric', month: 'long' }).format(new Date(x.tarih))));
            a.append(node('small', x.fiyat ? 'Hedef: ₺' + number(x.fiyat) : 'Teklife açık', 'load-price'));
            return a;
        }));
    }).catch(() => { });
})();
