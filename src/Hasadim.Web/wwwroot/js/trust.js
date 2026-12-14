'use strict';

// Güven göstergeleri: doğrulanmış rozeti, yıldız ortalaması, yorum listesi ve değerlendirme penceresi.
// Teklifler, talepler ve satıcı profili aynı parçaları kullanır.
window.HasadimTrust = (() => {
    const node = (tag, text, cls) => { const n = document.createElement(tag); if (text !== undefined) n.textContent = text; if (cls) n.className = cls; return n; };
    const score = v => new Intl.NumberFormat('tr-TR', { minimumFractionDigits: 1, maximumFractionDigits: 1 }).format(v);

    const verified = () => { const b = node('span', '✓ Doğrulanmış', 'trust-badge trust-ok'); b.title = 'Belgesi Hasadım ekibi tarafından kontrol edildi'; return b; };
    function rating(value, count) {
        const b = node('span', '★ ' + score(value) + (count ? ' (' + count + ')' : ''), 'trust-badge trust-star');
        b.setAttribute('translate', 'no');
        return b;
    }
    // Ad + rozetler; ad satıcı profiline bağlanır.
    function person(id, name, isVerified, value, count) {
        const root = node('span', undefined, 'trust-person');
        const link = node('a', name);
        link.href = '/html/satici.html?id=' + encodeURIComponent(id);
        link.setAttribute('translate', 'no');
        root.append(link);
        if (isVerified) root.append(verified());
        if (value) root.append(rating(value, count));
        return root;
    }

    function review(sourceId, name, done) {
        const dialog = node('dialog', undefined, 'offer-dialog');
        const form = node('form');
        const head = node('div', undefined, 'dialog-head');
        const close = node('button', '×', 'close');
        close.type = 'button'; close.setAttribute('aria-label', 'Kapat'); close.onclick = () => dialog.close();
        head.append(node('h2', 'Alışverişi değerlendir'), close);
        const who = node('p', name, 'muted'); who.setAttribute('translate', 'no');
        const stars = node('fieldset', undefined, 'star-input');
        stars.append(node('legend', 'Puanın'));
        // Sağdan sola dizilir; CSS seçili yıldızın solundakileri de boyar.
        for (let i = 5; i >= 1; i--) {
            const input = node('input'); input.type = 'radio'; input.name = 'stars'; input.value = String(i); input.id = 'star' + i; input.required = true;
            const label = node('label', '★'); label.htmlFor = input.id; label.setAttribute('aria-label', i + ' yıldız');
            stars.append(input, label);
        }
        const text = node('textarea'); text.rows = 3; text.maxLength = 500; text.placeholder = 'Ürün anlatıldığı gibi miydi, anlaşmaya uyuldu mu?';
        const field = node('label', 'Yorum (isteğe bağlı)'); field.append(text);
        const error = node('p', '', 'form-error'); error.setAttribute('role', 'alert');
        const send = node('button', 'Değerlendirmeyi gönder', 'primary'); send.type = 'submit';
        form.append(head, who, stars, field, node('small', 'Adın ve yorumun herkese açık görünür. Gönderdikten sonra değiştirilemez.', 'muted'), error, send);
        form.onsubmit = async e => {
            e.preventDefault();
            if (send.disabled) return;
            send.disabled = true; error.textContent = '';
            try {
                const r = await window.HasadimApi('/api/reviews', 'POST', { sourceId, stars: Number(new FormData(form).get('stars')), comment: text.value.trim() || null });
                dialog.close(); done(r?.mesaj || 'Değerlendirmen kaydedildi.');
            } catch (x) { error.textContent = x.message; send.disabled = false; }
        };
        dialog.append(form);
        dialog.addEventListener('close', () => dialog.remove());
        document.body.append(dialog);
        dialog.showModal();
    }

    async function reviews(root, userId, isAdmin) {
        const list = await window.HasadimApi('/api/reviews/' + encodeURIComponent(userId));
        root.replaceChildren();
        if (!list.length) { root.append(node('p', 'Henüz değerlendirme yok.', 'muted')); return; }
        for (const r of list) {
            const item = node('article', undefined, 'review-item');
            const head = node('div', undefined, 'review-head');
            const author = node('strong', r.authorName); author.setAttribute('translate', 'no');
            const stars = node('span', '★'.repeat(r.stars) + '☆'.repeat(5 - r.stars), 'review-stars');
            stars.setAttribute('role', 'img'); stars.setAttribute('aria-label', r.stars + ' yıldız');
            head.append(author, stars);
            item.append(head);
            if (r.comment) { const p = node('p', r.comment); p.setAttribute('translate', 'no'); item.append(p); }
            item.append(node('small', new Intl.DateTimeFormat('tr-TR', { day: 'numeric', month: 'long', year: 'numeric' }).format(new Date(r.createdAt + 'Z')), 'muted'));
            if (isAdmin) {
                const hide = node('button', 'Yorumu gizle', 'textbtn'); hide.type = 'button';
                hide.onclick = async () => { hide.disabled = true; try { await window.HasadimApi('/api/admin/reviews/' + r.id + '/hide', 'POST'); await reviews(root, userId, isAdmin); } catch (e) { hide.textContent = e.message; } };
                item.append(hide);
            }
            root.append(item);
        }
    }

    return { verified, rating, person, review, reviews };
})();
