import { date, money, number } from './format';

// Talepler: alım talebi, nakliye ilanı, açık artırma (Hasadim.Application/Trade.cs ile aynı değerler).
export const BUY = 0, FREIGHT = 1, AUCTION = 2;
export const KIND_NAMES = ['Alım talebi', 'Nakliye', 'Açık artırma'];
export const STATES = ['Açık', 'Tamamlandı', 'İptal edildi', 'Süresi doldu'];
export const BID_STATES = ['Yanıt bekliyor', 'Kabul edildi', 'Reddedildi', 'Geri çekildi', 'Geçildi'];

export interface TradeBid { id: string; bidderId: string; bidderName: string; bidderVerified: boolean; bidderRating?: number | null; amount: number; quantity?: number | null; note?: string | null; status: number; phone?: string | null; reviewed: boolean }
export interface Trade {
    id: string; kind: number; status: number; title: string; ownerId: string; ownerName: string; ownerVerified: boolean; ownerRating?: number | null; ownerReviewCount?: number;
    urun: string; miktar: number; kalan: number; birim: string; fiyat?: number | null; minArtis?: number | null; topBid?: number | null; bidCount: number;
    il: string; ilce: string; varisIl?: string | null; varisIlce?: string | null; tarih?: string | null; aciklama?: string | null; endsAt: string; isMine: boolean; hidden: boolean; bids: TradeBid[];
}

export const endsAt = (x: Pick<Trade, 'endsAt'>) => Date.parse(/(?:Z|[+-]\d{2}:\d{2})$/i.test(x.endsAt) ? x.endsAt : x.endsAt + 'Z');
export const isOpen = (x: Pick<Trade, 'status' | 'endsAt'>, now = Date.now()) => x.status === 0 && endsAt(x) > now;

export function remaining(x: Pick<Trade, 'status' | 'endsAt'>, now = Date.now()): string {
    if (!isOpen(x, now)) return x.status === 0 ? 'Sonuçlanıyor' : STATES[x.status] ?? '';
    const minutes = Math.max(1, Math.ceil((endsAt(x) - now) / 60000));
    return minutes < 60 ? minutes + ' dakika kaldı' : minutes < 1440 ? Math.floor(minutes / 60) + ' saat kaldı' : Math.floor(minutes / 1440) + ' gün kaldı';
}

// Türkçe sayı yazımı: "1.250,50", "1.250" ve "12.5" doğru okunur; geçersizse null.
export function parseAmount(text: string): number | null {
    const s = text.trim().replace(/\s/g, '');
    const n = Number(s.includes(',') || /^\d{1,3}(\.\d{3})+$/.test(s) ? s.replace(/\./g, '').replace(',', '.') : s);
    return s && Number.isFinite(n) && n > 0 ? n : null;
}

export function facts(x: Trade, lang: string): [string, string][] {
    const out: [string, string][] = [];
    if (x.kind === AUCTION) out.push([x.topBid ? 'En yüksek teklif' : 'Başlangıç fiyatı', money(x.topBid ?? x.fiyat ?? 0)], ['En az artış', money(x.minArtis ?? 0)]);
    else if (x.fiyat) out.push([x.kind === BUY ? 'Hedef fiyat' : 'Hedef ücret', money(x.fiyat) + (x.kind === BUY ? ' / ' + x.birim : '')]);
    out.push(['Miktar', number(x.miktar) + ' ' + x.birim]);
    if (x.kind === BUY && x.kalan !== x.miktar) out.push(['Kalan', number(Math.max(0, x.kalan)) + ' ' + x.birim]);
    out.push(x.kind === FREIGHT ? ['Güzergâh', `${x.il} / ${x.ilce} → ${x.varisIl} / ${x.varisIlce}`] : ['Konum', x.il + ' / ' + x.ilce]);
    if (x.tarih) out.push([x.kind === FREIGHT ? 'Yükleme tarihi' : 'İstenen tarih', date(x.tarih, lang)]);
    out.push(['Teklif sayısı', String(x.bidCount)]);
    return out;
}
