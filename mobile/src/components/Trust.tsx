import { useState } from 'react';
import { Pressable, View } from 'react-native';
import { post } from '../lib/api';
import { useApp } from '../lib/app-state';
import { number } from '../lib/format';
import { Icon } from './Icon';
import { Button, ErrorBox, Field, Sheet, Tag, toast, Txt } from './ui';

// Doğrulanmış rozeti ve yıldız ortalaması.
export function TrustTags({ verified, rating, count }: { verified?: boolean; rating?: number | null; count?: number }) {
    return <>
        {verified ? <Tag tone="green" label="✓ Doğrulanmış" /> : null}
        {rating ? <Tag tone="accent" raw label={'★ ' + number(rating, 1) + (count ? ' (' + count + ')' : '')} /> : null}
    </>;
}

// Kabul edilmiş bir teklifin karşı tarafını değerlendirme penceresi.
export function ReviewSheet({ target, onClose, onDone }: { target: { id: string; name: string } | null; onClose: () => void; onDone: () => void }) {
    const { colors: c, t } = useApp();
    const [stars, setStars] = useState(0);
    const [comment, setComment] = useState('');
    const [busy, setBusy] = useState(false);
    const [error, setError] = useState<string | null>(null);
    async function send() {
        if (!target || busy) return;
        if (!stars) { setError('Önce puan ver.'); return; }
        setBusy(true); setError(null);
        try {
            const r = await post<{ mesaj: string }>('/api/reviews', { sourceId: target.id, stars, comment: comment.trim() || null });
            toast(r.mesaj); setStars(0); setComment(''); onDone();
        } catch (e) { setError(e instanceof Error ? e.message : 'İşlem tamamlanamadı.'); } finally { setBusy(false); }
    }
    return (
        <Sheet visible={Boolean(target)} onClose={onClose} title="Alışverişi değerlendir">
            <Txt raw muted>{target?.name ?? ''}</Txt>
            <View style={{ flexDirection: 'row', gap: 6 }}>
                {[1, 2, 3, 4, 5].map(n => (
                    <Pressable key={n} onPress={() => setStars(n)} hitSlop={4} accessibilityRole="button" accessibilityState={{ selected: stars === n }} accessibilityLabel={n + ' ' + t('yıldız')}>
                        <Icon name="star" size={36} color={n <= stars ? '#d08a00' : c.line} width={n <= stars ? 3 : 1.9} />
                    </Pressable>
                ))}
            </View>
            <Field label="Yorum (isteğe bağlı)" value={comment} onChangeText={setComment} maxLength={500} multiline style={{ minHeight: 80 }} />
            <Txt muted size={12.5}>Adın ve yorumun herkese açık görünür. Gönderdikten sonra değiştirilemez.</Txt>
            {error ? <ErrorBox message={error} /> : null}
            <Button title="Değerlendirmeyi gönder" busy={busy} onPress={send} />
        </Sheet>
    );
}
