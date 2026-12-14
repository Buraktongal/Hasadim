import { useLocalSearchParams } from 'expo-router';
import { useCallback, useEffect, useMemo, useState } from 'react';
import { FlatList, Linking, Pressable, View } from 'react-native';
import { Card, Empty, ErrorBox, Field, Header, Segmented, Spinner, Txt } from '../components/ui';
import { get } from '../lib/api';
import { useApp } from '../lib/app-state';
import { date, money, number } from '../lib/format';
import type { MarketPrices } from '../lib/types';

// Hal fiyatları: Türkiye geneli (Ticaret Bakanlığı) veya İzmir hali (CC BY 4.0).
export default function Prices() {
    const { colors: c, t, lang } = useApp();
    const params = useLocalSearchParams<{ urun?: string }>();
    const [data, setData] = useState<MarketPrices | null>(null);
    const [error, setError] = useState<string | null>(null);
    const [q, setQ] = useState(params.urun ?? '');
    const [source, setSource] = useState('turkiye');
    const izmir = source === 'izmir';
    const load = useCallback(async () => {
        setError(null); setData(null);
        try { setData(await get<MarketPrices>('/api/hal-fiyatlari?kaynak=' + source)); } catch (e) { setError(e instanceof Error ? e.message : 'Fiyatlar yüklenemedi.'); }
    }, [source]);
    useEffect(() => { void load(); }, [load]);
    const items = useMemo(() => {
        const n = q.trim().toLocaleLowerCase('tr');
        return (data?.items ?? []).filter(x => !n || x.name.toLocaleLowerCase('tr').includes(n) || (x.urun ?? '').toLocaleLowerCase('tr').includes(n));
    }, [data, q]);
    return (
        <View style={{ flex: 1, backgroundColor: c.bg }}>
            <Header title="Hal fiyatları" />
            <View style={{ padding: 12, paddingBottom: 4, gap: 6 }}>
                <Segmented value={source} onChange={setSource} options={[['turkiye', 'Türkiye geneli'], ['izmir', 'İzmir hali']]} />
                <Field label="Ürün ara" value={q} onChangeText={setQ} maxLength={60} placeholder="Ör. domates" />
                {data?.tarih ? <Txt raw weight="700" size={13.5}>{t(izmir ? 'İzmir hali' : 'Türkiye geneli') + ' · ' + date(data.tarih, lang)}</Txt> : null}
            </View>
            {error ? <View style={{ padding: 12 }}><ErrorBox message={error} onRetry={load} /></View> : !data ? <View style={{ padding: 40, alignItems: 'center' }}><Spinner size={46} /></View> : (
                <FlatList data={items} keyExtractor={x => x.name + x.birim} keyboardShouldPersistTaps="handled" contentContainerStyle={{ padding: 12, gap: 8, paddingBottom: 40 }}
                    ListEmptyComponent={<Empty title={data.tarih ? 'Bu aramaya uyan ürün yok.' : 'Hal fiyatları henüz alınamadı. Daha sonra tekrar bak.'} />}
                    ListFooterComponent={
                        <View style={{ gap: 4, paddingTop: 8 }}>
                            <Txt muted size={12.5}>{izmir ? 'Kaynak: İzmir Büyükşehir Belediyesi Açık Veri Portalı' : 'Kaynak: T.C. Ticaret Bakanlığı Hal Kayıt Sistemi'}</Txt>
                            {izmir ? <Pressable accessibilityRole="link" onPress={() => void Linking.openURL('https://creativecommons.org/licenses/by/4.0/deed.tr')}><Txt raw size={12.5} color={c.green2}>CC BY 4.0</Txt></Pressable>
                                : <Txt muted size={12.5}>Fiyatlar, Türkiye genelinde sisteme bildirilen satışların ortalamasıdır. Aynı çeşidin geleneksel, iyi tarım ve organik satışları işlem hacmine göre birleştirilmiştir.</Txt>}
                            <Txt muted size={12.5}>Ürün adları ve birimler sadeleştirilmiştir. Fiyatlar bilgi amaçlıdır; değişim bir önceki bültene göredir.</Txt>
                        </View>
                    }
                    renderItem={({ item: x }) => {
                        const diff = x.oncekiOrtalama ? Math.round(((x.avgPrice - x.oncekiOrtalama) / x.oncekiOrtalama) * 1000) / 10 : 0;
                        return (
                            <Card>
                                <View style={{ flexDirection: 'row', justifyContent: 'space-between', gap: 10 }}>
                                    <View style={{ flex: 1 }}><Txt raw weight="800">{x.name}</Txt><Txt raw muted size={13}>{x.minPrice && x.maxPrice ? money(x.minPrice) + ' – ' + money(x.maxPrice) : t('Satılan') + ': ' + number(x.hacim ?? 0, 0) + ' ' + x.birim}</Txt></View>
                                    <View style={{ alignItems: 'flex-end' }}>
                                        <Txt raw weight="900">{money(x.avgPrice) + ' / ' + x.birim}</Txt>
                                        {diff ? <Txt raw size={13} weight="700" color={diff > 0 ? c.danger : c.green2}>{(diff > 0 ? '▲ %' : '▼ %') + number(Math.abs(diff), 1)}</Txt> : null}
                                    </View>
                                </View>
                            </Card>
                        );
                    }} />
            )}
        </View>
    );
}
