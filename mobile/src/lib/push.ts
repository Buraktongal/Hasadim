import Constants from 'expo-constants';
import { Platform } from 'react-native';
import { post } from './api';
import { openAppLink } from './links';

// Anlık bildirim. Expo (EAS) proje kimliği app.json → extra.eas.projectId içinde yoksa hiçbir şey yapılmaz;
// izin penceresi de açılmaz. Kitaplık bu yüzden yalnızca gerektiğinde yüklenir.
const projectId = (): string | undefined => Constants.expoConfig?.extra?.eas?.projectId ?? Constants.easConfig?.projectId;
const enabled = () => Platform.OS !== 'web' && Boolean(projectId());
const load = () => import('expo-notifications');

let token: string | null = null;

// Giriş yapılınca çağrılır: izin ister, cihaz anahtarını sunucuya kaydeder.
export async function registerPush() {
    if (!enabled()) return;
    try {
        const N = await load();
        if (Platform.OS === 'android') await N.setNotificationChannelAsync('default', { name: 'Hasadım', importance: N.AndroidImportance.DEFAULT });
        const current = await N.getPermissionsAsync();
        const granted = current.granted || (current.canAskAgain && (await N.requestPermissionsAsync()).granted);
        if (!granted) return;
        token = (await N.getExpoPushTokenAsync({ projectId: projectId() })).data;
        await post('/api/me/push-token', { token });
    } catch { /* bildirim isteğe bağlıdır; uygulama bildirimsiz de çalışır */ }
}

// Çıkıştan önce çağrılır: bu cihaza eski hesabın bildirimleri gelmesin.
export async function unregisterPush() {
    if (!token) return;
    try { await post('/api/me/push-token/remove', { token }); } catch { /* oturum zaten kapanmış olabilir */ }
    token = null;
}

// Bildirime dokununca ilgili ekran açılır (yalnızca bilinen uygulama adresleri).
export function listenPushTaps(): () => void {
    if (!enabled()) return () => undefined;
    let remove: (() => void) | undefined;
    let stopped = false;
    void load().then(N => {
        if (stopped) return;
        N.setNotificationHandler({ handleNotification: async () => ({ shouldShowBanner: true, shouldShowList: true, shouldPlaySound: false, shouldSetBadge: false }) });
        const open = (link: unknown) => { if (typeof link === 'string') openAppLink(link); N.clearLastNotificationResponse(); };
        const last = N.getLastNotificationResponse();
        if (last) open(last.notification.request.content.data?.link);
        const sub = N.addNotificationResponseReceivedListener(r => open(r.notification.request.content.data?.link));
        remove = () => sub.remove();
    }).catch(() => undefined);
    return () => { stopped = true; remove?.(); };
}
