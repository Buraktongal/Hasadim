import { router, useLocalSearchParams } from 'expo-router';
import { useState } from 'react';
import { DateField } from '../components/DateWheel';
import { Button, ErrorBox, Field, Page, Segmented, Select, SignInRequired, toast, Txt } from '../components/ui';
import { post } from '../lib/api';
import { useApp } from '../lib/app-state';
import { categories, cities, districts } from '../lib/catalog';
import { AUCTION, BUY, FREIGHT, parseAmount } from '../lib/trade';

const HINTS = ['Aradığın ürünü yaz; o ürünü satanlara bildirim gider, teklifler sana gelir.', 'Yükünü ve güzergâhı yaz; taşıyıcılar toplam ücret teklif eder.',
    'Ürünün tamamı tek parça satılır. Süre dolunca en yüksek teklif kazanır; teklif geldikten sonra iptal edilemez.'];
const PRICES = ['Hedef birim fiyat (TL, isteğe bağlı)', 'Hedef toplam ücret (TL, isteğe bağlı)', 'Başlangıç fiyatı (toplam TL)'];
const EMPTY = { kategori: 'Meyve', urun: '', cesit: '', yuk: '', miktar: '', birim: 'kg', fiyat: '', minArtis: '', il: '', ilce: '', varisIl: '', varisIlce: '', tarih: '', aciklama: '', gun: '7' };

export default function NewTrade() {
    const { user } = useApp();
    const params = useLocalSearchParams<{ kind?: string; yuk?: string; miktar?: string; birim?: string; il?: string; ilce?: string }>();
    const [kind, setKind] = useState(['0', '1', '2'].includes(params.kind ?? '') ? Number(params.kind) : BUY);
    const [f, setF] = useState({ ...EMPTY, yuk: params.yuk ?? '', miktar: params.miktar ?? '', il: params.il ?? '', ilce: params.ilce ?? '', birim: params.birim ?? (params.kind === '1' ? 'ton' : 'kg') });
    const [busy, setBusy] = useState(false);
    const [error, setError] = useState<string | null>(null);
    const set = (patch: Partial<typeof EMPTY>) => setF(old => ({ ...old, ...patch }));
    if (!user) return <Page title="Yeni talep yayımla"><SignInRequired /></Page>;
    const freight = kind === FREIGHT;
    const goods = categories.filter(c => !c.land && c.id !== 'Arazi');

    async function send() {
        const miktar = parseAmount(f.miktar), fiyat = f.fiyat.trim() ? parseAmount(f.fiyat) : null, minArtis = parseAmount(f.minArtis), gun = Number(f.gun);
        const problem = !(freight ? f.yuk.trim() : f.urun) ? (freight ? 'Taşınacak yükü yaz.' : 'Ürün seç.') : !miktar ? 'Geçerli bir miktar yaz.'
            : (f.fiyat.trim() || kind === AUCTION) && !fiyat ? 'Geçerli bir fiyat yaz.' : kind === AUCTION && !minArtis ? 'En az artış tutarını yaz.'
            : !f.il || !f.ilce || (freight && (!f.varisIl || !f.varisIlce)) ? 'İl ve ilçe seç.' : !Number.isInteger(gun) || gun < 1 ? 'Gün sayısını yaz.' : null;
        if (problem) { setError(problem); return; }
        setBusy(true); setError(null);
        try {
            const r = await post<{ id: string; mesaj: string }>('/api/talepler', {
                kind, kategori: freight ? null : f.kategori, urun: freight ? f.yuk.trim() : f.urun, cesit: freight ? null : f.cesit.trim() || null, miktar, birim: f.birim, fiyat,
                minArtis: kind === AUCTION ? minArtis : null, il: f.il, ilce: f.ilce, varisIl: freight ? f.varisIl : null, varisIlce: freight ? f.varisIlce : null,
                tarih: kind === AUCTION ? null : f.tarih || null, aciklama: f.aciklama.trim() || null, gun
            });
            toast(r.mesaj); router.replace({ pathname: '/talep/[id]', params: { id: r.id } });
        } catch (e) { setError(e instanceof Error ? e.message : 'İşlem tamamlanamadı.'); } finally { setBusy(false); }
    }

    return (
        <Page title="Yeni talep yayımla">
            <Segmented value={String(kind)} onChange={v => { setKind(Number(v)); set({ birim: v === '1' ? 'ton' : 'kg' }); }} options={[['0', 'Alım talebi'], ['1', 'Nakliye'], ['2', 'Açık artırma']]} />
            <Txt muted>{HINTS[kind]!}</Txt>
            {freight ? <Field label="Taşınacak yük" value={f.yuk} onChangeText={yuk => set({ yuk })} maxLength={100} placeholder="Ör. kasalı domates" /> : <>
                <Select label="Kategori" raw={false} value={f.kategori} options={goods.map(c => [c.id, c.name] as [string, string])} onChange={kategori => set({ kategori, urun: '' })} />
                <Select label="Ürün" value={f.urun} options={goods.find(c => c.id === f.kategori)?.products ?? []} onChange={urun => set({ urun })} />
                <Field label="Çeşit (isteğe bağlı)" value={f.cesit} onChangeText={cesit => set({ cesit })} maxLength={100} />
            </>}
            <Field label="Miktar" value={f.miktar} onChangeText={miktar => set({ miktar })} keyboardType="decimal-pad" />
            <Select label="Birim" value={f.birim} options={['kg', 'ton', 'balya']} onChange={birim => set({ birim })} />
            <Field label={PRICES[kind]!} value={f.fiyat} onChangeText={fiyat => set({ fiyat })} keyboardType="decimal-pad" />
            {kind === AUCTION ? <Field label="En az artış (TL)" value={f.minArtis} onChangeText={minArtis => set({ minArtis })} keyboardType="decimal-pad" />
                : <DateField label="Tarih (isteğe bağlı)" value={f.tarih} onChange={tarih => set({ tarih })} minYear={new Date().getFullYear()} maxYear={new Date().getFullYear() + 1} />}
            <Select label="İl" value={f.il} options={cities} onChange={il => set({ il, ilce: '' })} />
            <Select label="İlçe" value={f.ilce} options={districts(f.il)} disabled={!f.il} onChange={ilce => set({ ilce })} />
            {freight ? <>
                <Select label="Varış ili" value={f.varisIl} options={cities} onChange={varisIl => set({ varisIl, varisIlce: '' })} />
                <Select label="Varış ilçesi" value={f.varisIlce} options={districts(f.varisIl)} disabled={!f.varisIl} onChange={varisIlce => set({ varisIlce })} />
            </> : null}
            <Field label="Kaç gün yayında kalsın?" value={f.gun} onChangeText={gun => set({ gun })} keyboardType="number-pad" maxLength={2} />
            <Field label="Açıklama (isteğe bağlı)" value={f.aciklama} onChangeText={aciklama => set({ aciklama })} maxLength={1000} multiline style={{ minHeight: 90 }} />
            {error ? <ErrorBox message={error} /> : null}
            <Button title="Yayımla" kind="accent" busy={busy} onPress={send} />
        </Page>
    );
}
