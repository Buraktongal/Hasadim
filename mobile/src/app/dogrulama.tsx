import { useCallback, useEffect, useState } from 'react';
import { Image, View } from 'react-native';
import { Button, Card, ErrorBox, Loading, Notice, Page, Segmented, SignInRequired, toast, Txt } from '../components/ui';
import { api, get } from '../lib/api';
import { useApp } from '../lib/app-state';
import { appendPhoto, pickPhotos, type PickedPhoto } from '../lib/photos';

interface State { verified: boolean; last?: { kind: string; status: number; note?: string | null } | null }

// Belgeyle hesap doğrulama: vergi levhası veya ÇKS belgesinin fotoğrafı.
export default function Verification() {
    const { user, t } = useApp();
    const [state, setState] = useState<State | null>(null);
    const [kind, setKind] = useState('VergiLevhasi');
    const [photo, setPhoto] = useState<PickedPhoto | null>(null);
    const [busy, setBusy] = useState(false);
    const [error, setError] = useState<string | null>(null);
    const load = useCallback(async () => {
        if (!user) return;
        try { setState(await get<State>('/api/verification')); setError(null); } catch (e) { setError(e instanceof Error ? e.message : 'İşlem tamamlanamadı.'); }
    }, [user]);
    useEffect(() => { void load(); }, [load]);

    async function pick(source: 'camera' | 'library') {
        try {
            const r = await pickPhotos(source, 1);
            if ('photos' in r) { if (r.photos[0]) setPhoto(r.photos[0]); } else toast('denied' in r ? 'Kamera izni gerekli' : r.error);
        } catch { toast('Fotoğraf hazırlanamadı. Başka bir fotoğraf dene.'); }
    }
    async function send() {
        if (!photo || busy) return;
        setBusy(true); setError(null);
        try {
            const form = new FormData();
            form.append('kind', kind); appendPhoto(form, 'file', photo, 0);
            toast((await api<{ mesaj: string }>('/api/verification', { method: 'POST', body: form })).mesaj);
            setPhoto(null); await load();
        } catch (e) { setError(e instanceof Error ? e.message : 'İşlem tamamlanamadı.'); } finally { setBusy(false); }
    }

    if (!user) return <Page title="Hesap doğrulama"><SignInRequired /></Page>;
    const waiting = state?.last?.status === 0;
    return (
        <Page title="Hesap doğrulama">
            <Txt>Vergi levhanı veya Çiftçi Kayıt Sistemi (ÇKS) belgeni yükle; kontrol edilince profilinde ve ilanlarında “Doğrulanmış” rozeti görünsün.</Txt>
            {error ? <ErrorBox message={error} onRetry={state ? undefined : load} /> : null}
            {!state ? (error ? null : <Loading />) : <>
                {state.verified ? <Notice message="✓ Hesabın doğrulanmış. Rozetin profilinde ve ilanlarında görünüyor." />
                    : waiting ? <Notice message="Belgen inceleniyor. Sonucu bildirimlerinde göreceksin." />
                    : state.last?.status === 2 ? <Notice tone="danger" message={t('Son belgen onaylanmadı.') + ' ' + (state.last.note ?? '')} /> : null}
                {!state.verified && !waiting ? (
                    <Card>
                        <Segmented value={kind} onChange={setKind} options={[['VergiLevhasi', 'Vergi levhası'], ['CKS', 'ÇKS belgesi']]} />
                        {photo ? <Image source={{ uri: photo.uri }} style={{ width: '100%', height: 220 }} resizeMode="contain" accessibilityLabel={t('Seçilen belge')} /> : null}
                        <View style={{ flexDirection: 'row', gap: 8 }}>
                            <View style={{ flex: 1 }}><Button title="Kamera" kind="secondary" small onPress={() => pick('camera')} /></View>
                            <View style={{ flex: 1 }}><Button title="Galeri" kind="secondary" small onPress={() => pick('library')} /></View>
                        </View>
                        <Txt muted size={12.5}>Belgedeki adın, profilindeki ad veya firma adıyla aynı olmalı. T.C. kimlik numaranı kapatabilirsin.</Txt>
                        <Txt muted size={12.5}>Belgeni yalnızca Hasadım yöneticileri görür ve karar verilince sunucudan silinir.</Txt>
                        <Button title="Belgeyi gönder" disabled={!photo} busy={busy} onPress={send} />
                    </Card>
                ) : null}
            </>}
        </Page>
    );
}
