import { router } from 'expo-router';
import { useEffect, useState } from 'react';
import { get } from '../lib/api';
import { useApp } from '../lib/app-state';
import { date, isLand, money } from '../lib/format';
import type { Listing, MarketPrices } from '../lib/types';
import { Button, Card, Txt } from './ui';

// Toptan fiyat: Türkiye geneli ağırlıklı ortalama ve varsa İzmir halindeki aralık (bilgi amaçlı).
export function HalPrice({ listing: x }: { listing: Listing }) {
    const { t, lang, colors: c } = useApp();
    const [all, setAll] = useState<MarketPrices | null>(null);
    const [izmir, setIzmir] = useState<MarketPrices | null>(null);
    const land = isLand(x), product = x.meyveTuru, unit = x.birim || 'kg';
    useEffect(() => {
        if (land) return;
        const path = '/api/hal-fiyatlari?urun=' + encodeURIComponent(product);
        get<MarketPrices>(path).then(setAll).catch(() => undefined);
        get<MarketPrices>(path + '&kaynak=izmir').then(setIzmir).catch(() => undefined);
    }, [land, product]);
    const national = unit === 'kg' ? all?.ortalama : null;
    const rows = izmir?.items.filter(p => p.birim === unit) ?? [];
    if (!national && !rows.length) return null;
    return (
        <Card>
            <Txt weight="800">Hal fiyatı</Txt>
            {national ? <>
                <Txt raw weight="900" size={18} color={c.green2}>{money(national) + ' / ' + unit}</Txt>
                <Txt raw muted size={12.5}>{t('Türkiye geneli ortalama') + ' · ' + date(all?.tarih, lang) + ' · ' + t('Kaynak: T.C. Ticaret Bakanlığı Hal Kayıt Sistemi')}</Txt>
            </> : null}
            {rows.length ? <>
                <Txt raw weight="800" size={national ? 15 : 18} color={national ? undefined : c.green2}>{money(Math.min(...rows.map(p => p.minPrice ?? p.avgPrice))) + ' – ' + money(Math.max(...rows.map(p => p.maxPrice ?? p.avgPrice))) + ' / ' + unit}</Txt>
                <Txt raw muted size={12.5}>{t('İzmir hali') + ' · ' + date(izmir?.tarih, lang) + ' · ' + t('Kaynak: İzmir Büyükşehir Belediyesi Açık Veri Portalı') + ' (CC BY 4.0)'}</Txt>
            </> : null}
            <Button title="Tüm hal fiyatları →" kind="plain" small onPress={() => router.push({ pathname: '/hal-fiyatlari', params: { urun: product } })} />
        </Card>
    );
}
