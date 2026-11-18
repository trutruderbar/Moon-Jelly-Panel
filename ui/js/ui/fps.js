// Keep process Present() rate and monitor refresh rate as separate quantities.
export function fpsView(value, info, hz, display) {
  const active = info?.source === 'PresentMon' && info?.state === 'live' && Number.isFinite(value) && value > 0;
  const status = { disabled: '已關閉', waiting: '待偵測', sampling: '等待幀資料', permission: '需要權限', unsupported: '資料格式不支援', unavailable: '無法取得' };
  return {
    active,
    value: active ? String(Math.round(value * 10) / 10) : '—',
    label: active ? '程式 FPS' : `FPS · ${status[info?.state] || '待偵測'}`,
    refresh: Number.isFinite(hz) && hz > 1 ? (display ? display + ' · ' : '螢幕 ') + hz + ' Hz' : '',
    title: [info?.name, info?.detail, active ? '呈現幀率；不等於螢幕 Hz，也不保證等於含補幀的顯示幀率。' : null].filter(Boolean).join(' · '),
  };
}
