// 天氣 (C3)：ipapi.co 定位 + open-meteo 現在天氣，30 分鐘快取。
import { store } from '../core/store.js';
import * as bridge from '../core/bridge.js';

let weather = null;
const subs = new Set();
export const WMO = (c) => (c === 0 ? '☀️' : c <= 2 ? '⛅' : c === 3 ? '☁️' : c <= 48 ? '🌫️' : c <= 57 ? '🌦️' : c <= 67 ? '🌧️' : c <= 77 ? '🌨️' : c <= 82 ? '🌧️' : c <= 86 ? '🌨️' : '⛈️');
export const weatherNow = () => weather;
export function onWeather(fn) { subs.add(fn); return () => subs.delete(fn); }
export async function fetchWeather() {
  try {
    const cache = store.get('weather.cache');
    if (cache && Date.now() - cache.at < 30 * 60000) { weather = cache; subs.forEach((f) => f(weather)); return; }
    const geo = JSON.parse(await bridge.call('net.get', { url: 'https://ipapi.co/json/' }));
    const data = JSON.parse(await bridge.call('net.get', {
      url: `https://api.open-meteo.com/v1/forecast?latitude=${geo.latitude}&longitude=${geo.longitude}&current_weather=true&daily=weathercode,temperature_2m_max,temperature_2m_min&timezone=auto`,
    }));
    weather = {
      t: Math.round(data.current_weather.temperature), c: data.current_weather.weathercode, city: geo.city || '', at: Date.now(),
      days: (data.daily && data.daily.time ? data.daily.time : []).slice(0, 3).map((d, i) => ({
        c: data.daily.weathercode[i], hi: Math.round(data.daily.temperature_2m_max[i]), lo: Math.round(data.daily.temperature_2m_min[i]),
      })),
    };
    store.set('weather.cache', weather);
    subs.forEach((f) => f(weather));
  } catch { /* 離線就沒有天氣 */ }
}
