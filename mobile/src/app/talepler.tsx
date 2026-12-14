import { router, useFocusEffect, useLocalSearchParams } from 'expo-router';
import { useCallback, useState } from 'react';
import { FlatList, Pressable, RefreshControl, ScrollView, View } from 'react-native';
import { TrustTags } from '../components/Trust';
import { Button, Card, Chip, Empty, ErrorBox, Header, Select, Spinner, Tag, Txt } from '../components/ui';
import { get } from '../lib/api';
import { useApp } from '../lib/app-state';
import { cities } from '../lib/catalog';
import { facts, isOpen, KIND_NAMES, remaining, type Trade } from '../lib/trade';
import type { Paged } from '../lib/types';

const TABS: [string, string][] = [['kind=0', 'Alım talepleri'], ['kind=1', 'Nakliye'], ['kind=2', 'Açık artırma'], ['box=mine', 'Taleplerim'], ['box=bids', 'Teklif verdiklerim']];

export default function Trades() {
    const { colors: c, t, user, lang } = useApp();
    const params = useLocalSearchParams<{ tur?: string }>();
    const [tab, setTab] = useState(params.tur === 'nakliye' ? 'kind=1' : params.tur === 'artirma' ? 'kind=2' : 'kind=0');
    const [from, setFrom] = useState('');
    const [to, setTo] = useState('');
    const freight = tab === 'kind=1';
    const route = freight ? (from ? '&il=' + encodeURIComponent(from) : '') + (to ? '&varisIl=' + encodeURIComponent(to) : '') : '';
    const [items, setItems] = useState<Trade[] | null>(null);
    const [page, setPage] = useState(1);
    const [total, setTotal] = useState(0);
    const [error, setError] = useState<string | null>(null);
    const [refreshing, setRefreshing] = useState(false);

    const load = useCallback(async (next = 1) => {
        setError(null);
        try {
            const r = await get<Paged<Trade>>('/api/talepler?' + tab + route + '&page=' + next);
            setItems(old => (next === 1 ? r.items : [...(old ?? []), ...r.items.filter(x => !old?.some(o => o.id === x.id))]));
            setPage(next); setTotal(r.total);
        } catch (e) { setError(e instanceof Error ? e.message : 'Talepler yüklenemedi.'); setItems(old => old ?? []); }
    }, [tab, route]);
    useFocusEffect(useCallback(() => { setItems(null); void load(); }, [load]));

    return (
        <View style={{ flex: 1, backgroundColor: c.bg }}>
            <Header title={freight ? 'Nakliye' : 'Talepler'} />
            <View>
                <ScrollView horizontal showsHorizontalScrollIndicator={false} contentContainerStyle={{ padding: 12, paddingBottom: 4, gap: 8 }}>
                    {TABS.filter(([k]) => user || !k.startsWith('box')).map(([k, label]) => <Chip key={k} label={label} active={tab === k} onPress={() => setTab(k)} />)}
                </ScrollView>
            </View>
            <View style={{ paddingHorizontal: 12, paddingVertical: 8, gap: 8 }}>
                {freight ? <>
                    <View style={{ flexDirection: 'row', gap: 10 }}>
                        <View style={{ flex: 1 }}><Select label="Nereden" value={from} options={cities} onChange={setFrom} allowEmpty /></View>
                        <View style={{ flex: 1 }}><Select label="Nereye" value={to} options={cities} onChange={setTo} allowEmpty /></View>
                    </View>
                    {from || to ? <Button title="⇄ Dönüş yükü ara" kind="secondary" small onPress={() => { setFrom(to); setTo(from); }} /> : null}
                </> : null}
                <Button title={freight ? 'Yük ilanı ver' : 'Yeni talep yayımla'} small onPress={() => router.push(user ? { pathname: '/talep-ver', params: { kind: tab.startsWith('kind=') ? tab.slice(5) : '0' } } : '/giris')} />
            </View>
            {error ? <View style={{ padding: 12 }}><ErrorBox message={error} onRetry={() => load()} /></View> : null}
            {items === null ? <View style={{ padding: 40, alignItems: 'center' }}><Spinner size={46} /></View> : (
                <FlatList data={items} keyExtractor={x => x.id} contentContainerStyle={{ padding: 12, paddingTop: 4, gap: 10, paddingBottom: 40 }}
                    refreshControl={<RefreshControl refreshing={refreshing} onRefresh={async () => { setRefreshing(true); await load(); setRefreshing(false); }} tintColor={c.green2} colors={[c.green2]} />}
                    onEndReachedThreshold={0.4} onEndReached={() => { if (items.length && items.length < total) void load(page + 1); }}
                    ListEmptyComponent={error ? undefined : <Empty title={freight ? 'Bu güzergâhta şu an yük yok' : 'Şu an açık kayıt yok'} text={freight ? 'İlleri değiştir veya kendi yükünü yayımla. Profilinde faaliyetini “Nakliyeci” seçersen ilindeki yeni yükler sana bildirilir.' : 'Yeni bir talep yayımla, teklifler sana gelsin.'} />}
                    renderItem={({ item: x }) => (
                        <Pressable accessibilityRole="button" onPress={() => router.push({ pathname: '/talep/[id]', params: { id: x.id } })}>
                            <Card>
                                <Txt raw weight="800" size={16.5}>{x.title}</Txt>
                                <View style={{ flexDirection: 'row', gap: 6, flexWrap: 'wrap', alignItems: 'center' }}>
                                    <Tag tone={isOpen(x) ? 'green' : 'muted'} label={isOpen(x) ? KIND_NAMES[x.kind]! : remaining(x)} />
                                    {isOpen(x) ? <Tag tone="accent" label={remaining(x)} /> : null}
                                    <Txt raw size={13}>{x.ownerName}</Txt>
                                    <TrustTags verified={x.ownerVerified} rating={x.ownerRating} count={x.ownerReviewCount} />
                                </View>
                                {facts(x, lang).slice(0, 4).map(([k, v]) => <Txt key={k} raw muted size={13.5}>{t(k) + ': ' + v}</Txt>)}
                            </Card>
                        </Pressable>
                    )} />
            )}
        </View>
    );
}
