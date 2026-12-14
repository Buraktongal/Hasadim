'use strict';

// Belgeyle hesap doğrulama: vergi levhası veya ÇKS belgesinin fotoğrafı yüklenir, yönetici inceler.
(() => {
    const api = window.HasadimApi;
    const $ = s => document.querySelector(s);
    const form = $('#verifyForm');
    const KIND = { VergiLevhasi: 'Vergi levhası', CKS: 'ÇKS belgesi' };

    async function load() {
        const data = await api('/api/verification');
        const last = data.last;
        $('#centerStatus').textContent = data.verified ? '✓ Hesabın doğrulanmış. Rozetin profilinde ve ilanlarında görünüyor.'
            : last?.status === 0 ? KIND[last.kind] + ' inceleniyor. Sonucu bildirimlerinde göreceksin.'
            : last?.status === 2 ? 'Son belgen onaylanmadı. Gerekçe: ' + (last.note || '—')
            : last?.status === 1 ? 'Adın veya firma adın değiştiği için rozetin kalktı. Yeni adınla tekrar belge yükle.'
            : 'Hesabın henüz doğrulanmadı.';
        form.hidden = data.verified || last?.status === 0;
    }

    form.onsubmit = async e => {
        e.preventDefault();
        const send = form.querySelector('[type=submit]'), error = form.querySelector('.form-error');
        if (send.disabled) return;
        error.textContent = '';
        const file = form.elements.file.files[0];
        if (!file || file.size > 6000000) { error.textContent = 'En fazla 6 MB boyutunda bir fotoğraf seç.'; return; }
        send.disabled = true;
        try {
            const token = (await (await fetch('/api/csrf')).json()).token;
            const r = await fetch('/api/verification', { method: 'POST', headers: { 'X-CSRF-TOKEN': token }, body: new FormData(form) });
            const body = await r.json().catch(() => null);
            if (!r.ok) throw Error(body?.mesaj || 'Belge yüklenemedi.');
            form.reset();
            await load();
        } catch (x) { error.textContent = x.message; }
        finally { send.disabled = false; }
    };
    const run = load().catch(e => { if (e.status === 401) location.href = api.loginUrl(); else $('#centerStatus').textContent = e.message; });
    window.HasadimLoading?.track?.(run);
})();
