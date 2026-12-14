import { router, useFocusEffect, useLocalSearchParams } from 'expo-router';
import { useCallback, useState } from 'react';
import { Linking, Pressable, View } from 'react-native';
import { ReviewSheet, TrustTags } from '../../components/Trust';
import { Button, Card, ErrorBox, Eyebrow, Field, Loading, Page, Tag, toast, Txt, useConfirm } from '../../components/ui';
import { get, post } from '../../lib/api';
import { useApp } from '../../lib/app-state';
import { money, number } from '../../lib/format';
import { AUCTION, BID_STATES, BUY, facts, isOpen, KIND_NAMES, parseAmount, remaining, type Trade } from '../../lib/trade';

export default function TradeDetail() {
    const { id } = useLocalSearchParams<{ id: string }>();
    const { colors: c, t, user, lang } = useApp();
    const confirm = useConfirm();
    const [x, setX] = useState<Trade | null>(null);
    const [error, setError] = useState<string | null>(null);
    const [amount, setAmount] = useState('');
    const [quantity, setQuantity] = useState('');
    const [note, setNote] = useState('');
    const [bidError, setBidError] = useState<string | null>(null);
    const [busy, setBusy] = useState(false);
    const [review, setReview] = useState<{ id: string; name: string } | null>(null);

    const load = useCallback(async () => {
        try { setX(await get<Trade>('/api/talepler/' + encodeURIComponent(id))); setError(null); }
        catch (e) { setError(e instanceof Error ? e.message : 'Talep yüklenemedi.'); }
    }, [id]);
    // Açık artırmada en yüksek teklif değişebilir: ekran açıkken 15 saniyede bir yenilenir.
    const live = x?.kind === AUCTION && x.status === 0;
    useFocusEffect(useCallback(() => {
        void load();
        if (!live) return;
        const timer = setInterval(() => void load(), 15000);
        return () => clearInterval(timer);
    }, [load, live]));

    async function run(path: string, title: string, text: string, ok: string) {
        if (!await confirm.ask(title, t(text), ok, ok !== 'Kabul et')) return;
        setBusy(true);
        try { toast((await post<{ mesaj?: string }>('/api/talepler/' + id + path))?.mesaj ?? 'Tamam'); await load(); }
        catch (e) { toast(e instanceof Error ? e.message : 'İşlem tamamlanamadı.'); } finally { setBusy(false); }
    }
    async function bid() {
        if (!x || busy) return;
        const a = parseAmount(amount), q = x.kind === BUY ? parseAmount(quantity) : null;
        if (!a) { setBidError('Geçerli bir fiyat yaz.'); return; }
        if (x.kind === BUY && !q) { setBidError('Geçerli bir miktar yaz.'); return; }
        if (x.kind === AUCTION && !await confirm.ask('Teklif onaylansın mı?', money(a) + ' — ' + t('Açık artırmada teklif geri çekilemez. Kazanırsan telefon numaralarınız birbirinizle paylaşılır.'), 'Teklif ver')) return;
        setBusy(true); setBidError(null);
        try {
            toast((await post<{ mesaj: string }>('/api/talepler/' + id + '/teklif', { amount: a, quantity: q, note: note.trim() || null })).mesaj);
            setAmount(''); setQuantity(''); setNote(''); await load();
        } catch (e) { setBidError(e instanceof Error ? e.message : 'İşlem tamamlanamadı.'); } finally { setBusy(false); }
    }

    if (!x) return <Page title="Talep detayı">{error ? <ErrorBox message={error} onRetry={load} /> : <Loading />}</Page>;
    const open = isOpen(x);
    const pending = x.bids.some(b => b.status === 0);
    return (
        <Page title="Talep detayı">
            {error ? <ErrorBox message={error} onRetry={load} /> : null}
            <Card>
                <Eyebrow>{KIND_NAMES[x.kind]!}</Eyebrow>
                <Txt raw size={21} weight="900">{x.title}</Txt>
                <Pressable accessibilityRole="button" onPress={() => router.push({ pathname: '/satici/[id]', params: { id: x.ownerId } })} style={{ flexDirection: 'row', flexWrap: 'wrap', gap: 6, alignItems: 'center' }}>
                    <Txt raw weight="700" color={c.green2}>{x.ownerName}</Txt><TrustTags verified={x.ownerVerified} rating={x.ownerRating} count={x.ownerReviewCount} />
                </Pressable>
                <View style={{ flexDirection: 'row' }}><Tag tone={open ? 'accent' : 'muted'} label={remaining(x)} /></View>
                {facts(x, lang).map(([k, v]) => (
                    <View key={k} style={{ flexDirection: 'row', justifyContent: 'space-between', gap: 12 }}><Txt muted size={14}>{k}</Txt><View style={{ flexShrink: 1 }}><Txt raw weight="700" size={14}>{v}</Txt></View></View>
                ))}
                {x.aciklama ? <Txt raw>{x.aciklama}</Txt> : null}
                {x.isMine && open && !(x.kind === AUCTION && x.bidCount) ? <Button title="Talebi kapat" kind="secondary" small busy={busy} onPress={() => run('/kapat', 'Talep kapatılsın mı?', 'Talep yayından kalkacak, bekleyen teklifler reddedilecek.', 'Kapat')} /> : null}
            </Card>
            {open && !x.isMine ? (
                <Card>
                    <Txt weight="800" size={17}>Teklif ver</Txt>
                    {!user ? <Button title="Teklif vermek için giriş yap" onPress={() => router.push('/giris')} />
                        : pending ? <Txt>{x.kind === AUCTION ? 'En yüksek teklif senin. Geçilirsen bildirim alırsın.' : 'Teklifin yanıt bekliyor.'}</Txt> : <>
                            <Field label={[`Fiyatın (TL / ${x.birim})`, 'Toplam ücretin (TL)', 'Teklifin (toplam TL)'][x.kind]!} value={amount} onChangeText={setAmount} keyboardType="decimal-pad"
                                placeholder={x.kind === AUCTION ? number(x.topBid ? x.topBid + (x.minArtis ?? 0) : x.fiyat ?? 0) : undefined} />
                            {x.kind === BUY ? <Field label={`Verebileceğin miktar (${x.birim})`} value={quantity} onChangeText={setQuantity} keyboardType="decimal-pad" placeholder={number(x.kalan)} /> : null}
                            <Field label="Not (isteğe bağlı)" value={note} onChangeText={setNote} maxLength={500} multiline style={{ minHeight: 70 }} />
                            <Txt muted size={12.5}>{x.kind === AUCTION ? 'Açık artırmada teklif geri çekilemez. Kazanırsan telefon numaralarınız birbirinizle paylaşılır.' : 'Teklifin kabul edilirse telefon numaralarınız birbirinizle paylaşılır.'}</Txt>
                            {bidError ? <ErrorBox message={bidError} /> : null}
                            <Button title="Teklifi gönder" kind="accent" busy={busy} onPress={bid} />
                        </>}
                </Card>
            ) : null}
            {x.isMine || x.bids.length ? <Txt weight="800" size={17}>{x.isMine ? 'Gelen teklifler' : 'Verdiğin teklifler'}</Txt> : null}
            {x.isMine && !x.bids.length ? <Txt muted>Henüz teklif gelmedi.</Txt> : null}
            {x.bids.map(b => (
                <Card key={b.id}>
                    <View style={{ flexDirection: 'row', flexWrap: 'wrap', gap: 6, alignItems: 'center' }}>
                        {x.isMine ? <><Txt raw weight="800">{b.bidderName}</Txt><TrustTags verified={b.bidderVerified} rating={b.bidderRating} /></> : <Txt weight="800">Teklifin</Txt>}
                        <Tag tone={b.status === 1 ? 'green' : b.status === 0 ? 'accent' : b.status === 2 ? 'danger' : 'muted'} label={x.kind === AUCTION && b.status === 0 ? 'En yüksek' : BID_STATES[b.status]!} />
                    </View>
                    <Txt raw weight="900" size={17} color={c.accent}>{money(b.amount) + (x.kind === BUY ? ' / ' + x.birim : '') + (b.quantity ? ' · ' + number(b.quantity) + ' ' + x.birim : '')}</Txt>
                    {b.note ? <Txt raw muted>“{b.note}”</Txt> : null}
                    {b.phone ? <Button raw title={t('Telefonla ara') + ': ' + b.phone} small onPress={() => void Linking.openURL('tel:' + b.phone!.replace(/[^0-9+]/g, ''))} /> : null}
                    {b.status === 1 && !b.reviewed ? <Button title="Değerlendir" kind="secondary" small onPress={() => setReview({ id: b.id, name: x.isMine ? b.bidderName : x.ownerName })} /> : null}
                    {b.status === 0 && open && x.kind !== AUCTION ? (x.isMine ? (
                        <View style={{ flexDirection: 'row', gap: 8 }}>
                            <View style={{ flex: 1 }}><Button title="Reddet" kind="danger" small busy={busy} onPress={() => run('/teklif/' + b.id + '/ret', 'Teklif reddedilsin mi?', 'Teklif reddedilecek ve sahibine bildirilecek.', 'Reddet')} /></View>
                            <View style={{ flex: 1 }}><Button title="Kabul et" small busy={busy} onPress={() => run('/teklif/' + b.id + '/kabul', 'Teklif kabul edilsin mi?', 'Teklif kabul edilecek ve telefon numaralarınız birbirinizle paylaşılacak.', 'Kabul et')} /></View>
                        </View>
                    ) : <Button title="Teklifi geri çek" kind="secondary" small busy={busy} onPress={() => run('/teklif/' + b.id + '/geri-cek', 'Teklif geri çekilsin mi?', 'Teklifin geri çekilecek.', 'Geri çek')} />) : null}
                </Card>
            ))}
            <ReviewSheet target={review} onClose={() => setReview(null)} onDone={() => { setReview(null); void load(); }} />
            {confirm.node}
        </Page>
    );
}
