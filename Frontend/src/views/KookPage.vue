<script setup lang="ts">
import { ref, onMounted, onUnmounted, computed } from 'vue';
import { MessagePlugin } from 'tdesign-vue-next';

const API = '/api/plugin/mslx-plugin-kajiuli-kook/kook';

// 每次改前端都要同步这里 + csproj + MSLXPluginEntry.cs + pluginEntry.ts，
// 页面上显示出来，方便一眼确认浏览器加载的是不是新包。
const APP_VERSION = '1.2.0';

// 配置必须给一份完整的空结构：模板里直接读 cfg.kook.xxx / cfg.servers，
// 初值若是 null，首屏渲染就会抛 TypeError，整个页面变黑
function emptyCfg() {
  return {
    kook: {
      token: '',
      guildId: '',
      ownerIds: [] as string[],
      msgType: 'card',
      card: { theme: 'primary', size: 'sm', title: '', color: '' },
      customCommands: [] as any[],
      customOwnerOnly: true,
      roles: {} as Record<string, string>,
      planNames: {} as Record<string, string>,
      auth: { apiRoot: '', registerUrl: '' },
    },
    servers: [] as any[],
  };
}

function mergeCfg(raw: any) {
  const base = emptyCfg();
  if (!raw || typeof raw !== 'object') return base;
  return {
    ...base,
    ...raw,
    kook: {
      ...base.kook,
      ...(raw.kook || {}),
      card: { ...base.kook.card, ...(raw.kook?.card || {}) },
      auth: { ...base.kook.auth, ...(raw.kook?.auth || {}) },
      ownerIds: raw.kook?.ownerIds || [],
      customCommands: raw.kook?.customCommands || [],
      roles: raw.kook?.roles || {},
      planNames: raw.kook?.planNames || {},
    },
    servers: Array.isArray(raw.servers) ? raw.servers : [],
  };
}

const saving = ref(false);
const busy = ref('');
const status = ref<any>({ kook: {}, stats: {}, servers: [] });
const cfg = ref<any>(emptyCfg());
const instances = ref<{ id: number; name: string; running: boolean }[]>([]);
const channels = ref<{ id: string; name: string }[]>([]);
const logs = ref<any[]>([]);
const bindings = ref<any[]>([]);
const tokenInput = ref('');
const ownerText = ref('');
const lastSeq = ref(0);
const tab = ref<'servers' | 'bot' | 'bindings' | 'logs'>('servers');
const pane = ref<'wire' | 'admin' | 'events' | 'push'>('wire');
const current = ref(0);

// 玩家与指令表单
const who = ref('');
const reason = ref('');
const item = ref('minecraft:diamond');
const itemCount = ref('1');
const target = ref('');
const mode = ref('survival');
const sayText = ref('');
const timeVal = ref('day');
const weatherVal = ref('clear');
const actionLog = ref<{ t: string; text: string }[]>([]);
const alertTexts = ref<Record<number, string>>({});
let timer: any = null;

// 宿主 SPA 的登录凭证存在 localStorage 的 mslx-web-token 里，
// 所有请求都要带 x-user-token，否则宿主直接返回 401「未提供认证凭证」。
// 裸fetch 不带这个头，所以之前面板一直拿不到数据。
function authHeaders(): Record<string, string> {
  const h: Record<string, string> = { 'Content-Type': 'application/json' };
  try {
    let t = localStorage.getItem('mslx-web-token');
    // 宿主将来若改了存储键名，兜底扫一遍含 token 的键
    if (!t) {
      for (let i = 0; i < localStorage.length; i++) {
        const k = localStorage.key(i) || '';
        if (/token/i.test(k)) {
          const v = localStorage.getItem(k);
          if (v && v.length > 20) { t = v; break; }
        }
      }
    }
    if (t) h['x-user-token'] = t;
  } catch {
    /* 隐私模式等场景读不到就跳过 */
  }
  return h;
}

async function api(path: string, opts: any = {}) {
  const res = await fetch(API + path, {
    ...opts,
    headers: { ...authHeaders(), ...(opts.headers || {}) },
  });
  let json: any = null;
  try {
    json = await res.json();
  } catch {
    throw new Error(`请求失败（HTTP ${res.status}）`);
  }
  if (res.status === 401) {
    throw new Error('面板登录已失效，请重新登录 MSLX 面板后再刷新本页');
  }
  if (json.code !== 200) throw new Error(json.message || '请求失败');
  return json.data;
}

async function loadAll() {
  try {
    const [st, cf, inst] = await Promise.all([
      api('/status'),
      api('/config'),
      api('/instances'),
    ]);
    status.value = { kook: {}, stats: {}, servers: [], ...(st || {}) };
    cfg.value = mergeCfg(cf?.config);
    instances.value = Array.isArray(inst) ? inst : [];
    // 老配置可能缺事件开关/子对象，补齐空结构，避免模板读 .open 抛错
    cfg.value.servers.forEach((s: any) => {
      if (!s.events) s.events = { open: true, close: true, restart: false, offline: true, recover: false, join: false, quit: false, death: false, count: false };
      if (!s.broadcast) s.broadcast = { enabled: false, minutes: 30, text: '服务器 {服名} 正在运行，当前在线 {在线} 人：{玩家}' };
      if (!s.alert) s.alert = { enabled: false, keywords: ['Exception', 'crash', 'OutOfMemory', 'Cannot keep up'], cooldownMinutes: 10 };
      alertTexts.value[s.instanceId] = (s.alert.keywords || []).join('\n');
    });
    ownerText.value = (cfg.value.kook.ownerIds || []).join(',');
    if (current.value >= cfg.value.servers.length) current.value = Math.max(0, cfg.value.servers.length - 1);
  } catch (e: any) {
    MessagePlugin.error(e.message);
  }
}

async function loadChannels() {
  try {
    channels.value = await api('/channels' + (cfg.value?.kook.guildId ? '?guildId=' + encodeURIComponent(cfg.value.kook.guildId) : ''));
  } catch (e: any) {
    MessagePlugin.warning('拉频道列表失败：' + e.message);
  }
}

async function loadLogs() {
  try {
    const list = await api('/logs?count=120&after=' + lastSeq.value);
    if (list && list.length) {
      logs.value = [...logs.value, ...list].slice(-200);
      lastSeq.value = list[list.length - 1].seq;
    }
  } catch { /* 轮询失败不弹窗 */ }
}

async function loadBindings() {
  try {
    bindings.value = await api('/bindings');
  } catch { }
}

async function refresh() {
  try { status.value = await api('/status'); } catch { }
  await Promise.all([loadLogs(), loadBindings()]);
}

function addServer() {
  if (!cfg.value) return;
  const free = instances.value.find(i => !cfg.value.servers.some((s: any) => s.instanceId === i.id));
  cfg.value.servers.push({
    instanceId: free ? free.id : 0, name: free ? free.name : '', kookChannel: '', noticeChannel: '', cmdChannel: '',
    syncCode: '', chatBridge: true, allowCmd: true, offlineMinutes: 10, restartWindow: 300,
    events: { open: true, close: true, restart: false, offline: true, recover: false, join: false, quit: false, death: false, count: false },
    broadcast: { enabled: false, minutes: 30, text: '服务器 {服名} 正在运行，当前在线 {在线} 人：{玩家}' },
    alert: { enabled: false, keywords: ['Exception', 'crash', 'OutOfMemory', 'Cannot keep up'], cooldownMinutes: 10 },
  });
  const idx = cfg.value.servers.length - 1;
  alertTexts.value[cfg.value.servers[idx].instanceId] = 'Exception\ncrash\nOutOfMemory\nCannot keep up';
  current.value = idx;
  pane.value = 'wire';
}

function removeServer(i: any) {
  cfg.value?.servers.splice(Number(i), 1);
  if (current.value >= cfg.value!.servers.length) current.value = Math.max(0, cfg.value!.servers.length - 1);
}

async function save(restart = true) {
  if (!cfg.value) return;
  saving.value = true;
  try {
    cfg.value.kook.ownerIds = ownerText.value.split(/[,，\s]+/).map(s => s.trim()).filter(Boolean);
    cfg.value.servers.forEach((s: any) => {
      const t = alertTexts.value[s.instanceId];
      if (t !== undefined) s.alert.keywords = t.split('\n').map(x => x.trim()).filter(Boolean);
    });
    await api('/config', {
      method: 'POST',
      body: JSON.stringify({ config: cfg.value, token: tokenInput.value, restartGateway: restart }),
    });
    tokenInput.value = '';
    MessagePlugin.success(restart ? '已保存，正在按新配置重连 KOOK' : '已保存');
    await refresh();
  } catch (e: any) {
    MessagePlugin.error(e.message);
  } finally {
    saving.value = false;
  }
}

async function restartGateway() {
  busy.value = 'gateway';
  try {
    await api('/gateway/restart', { method: 'POST' });
    MessagePlugin.success('正在重连 KOOK');
    await refresh();
  } catch (e: any) {
    MessagePlugin.error(e.message);
  } finally {
    busy.value = '';
  }
}

async function sendTest() {
  busy.value = 'test';
  try {
    const r = await api('/test', { method: 'POST', body: JSON.stringify({}) });
    MessagePlugin.success('已发到频道 ' + r.channel);
  } catch (e: any) {
    MessagePlugin.error(e.message);
  } finally {
    busy.value = '';
  }
}

function pushLog(text: string) {
  actionLog.value = [{ t: new Date().toLocaleTimeString(), text }, ...actionLog.value].slice(0, 12);
}

async function runAction(action: string, a = '', b = '', c = '') {
  const srv = liveServer.value;
  if (!srv?.instanceId) { MessagePlugin.warning('先选一台服务器'); return; }
  if (!srv.running) { MessagePlugin.warning('这台服没在运行'); return; }
  busy.value = action;
  try {
    const r: any = await api('/action', {
      method: 'POST',
      body: JSON.stringify({ instanceId: srv.instanceId, action, a, b, c }),
    });
    const out = r?.output ? r.output : (r?.silent ? '（命令已发出，没有回显）' : '（没有回显）');
    pushLog(`${r?.command || action}\n${out}`);
    MessagePlugin.success('已执行 ' + (r?.command || action));
    await refresh();
  } catch (e: any) {
    MessagePlugin.error(e?.message || '执行失败');
    pushLog(`失败：${e?.message || ''}`);
  } finally {
    busy.value = '';
  }
}

async function removeBinding(kookId: string) {
  try {
    await api('/bindings/remove', { method: 'POST', body: JSON.stringify({ kookId }) });
    MessagePlugin.success('已解除绑定');
    await loadBindings();
  } catch (e: any) {
    MessagePlugin.error(e.message);
  }
}

function addCustom() {
  cfg.value?.kook.customCommands.push({ name: '', cmd: '' });
}
function removeCustom(i: any) {
  cfg.value?.kook.customCommands.splice(Number(i), 1);
}

const online = computed(() => status.value?.kook?.status === 'online');
const statusText = computed(() => {
  const s = status.value?.kook?.status;
  if (s === 'online') return status.value?.kook?.selfName ? `已上线：${status.value.kook.selfName}` : '已上线';
  if (s === 'connecting') return '正在连接…';
  if (s === 'error') return '连接失败';
  return '未连接';
});
const totalPlayers = computed(() =>
  (status.value?.servers || []).reduce((n: number, s: any) => n + (s.players || 0), 0)
);
const liveServer = computed(() =>
  status.value?.servers?.[current.value] || { players: 0, running: false, name: '', instanceId: 0 }
);
const curSrv = computed<any>(() => cfg.value?.servers?.[current.value] || null);

const channelOptions = computed(() => [
  { label: '（不填）', value: '' },
  ...channels.value.map(c => ({ label: c.name + ' · ' + c.id, value: c.id })),
]);
const instanceOptions = computed(() => instances.value.map(i => ({
  label: `${i.name} (#${i.id})${i.running ? ' 运行中' : ''}`,
  value: i.id,
})));

onMounted(async () => {
  await loadAll();
  await Promise.all([loadChannels(), loadLogs(), loadBindings()]);
  timer = setInterval(refresh, 4000);
});
onUnmounted(() => { if (timer) clearInterval(timer); });
</script>

<template>
  <div class="mslx-page kook-page">
    <!-- 顶部横幅 -->
    <section class="hero design-card">
      <div>
        <div class="eyebrow">KAJIULI KOOK BOT · {{ status?.kook?.selfName || '未连接' }}</div>
        <h1>KOOK Bot</h1>
        <p>KOOK 机器人：频道里 @ 一下就能查状态、开服停服；聊天互通、事件播报、定时告警、绑定都在这一页配。</p>
      </div>
      <div class="hero-actions">
        <button class="button ghost" :disabled="busy === 'gateway'" @click="restartGateway">
          {{ busy === 'gateway' ? '连接中…' : '重连 KOOK' }}
        </button>
        <button class="button primary" :disabled="busy === 'test'" @click="sendTest">发一条测试消息</button>
      </div>
    </section>

    <!-- 概览指标 -->
    <section class="metrics">
      <article class="design-card">
        <span>KOOK 连接</span>
        <strong class="kook-state" :class="{ ok: online }">{{ statusText }}</strong>
        <small>{{ status?.kook?.error || (online ? '长连接正常' : '填好 Token 后自动连') }}</small>
      </article>
      <article class="design-card"><span>在线玩家</span><strong>{{ totalPlayers }}</strong><small>所有已接服合计</small></article>
      <article class="design-card"><span>已接服务器</span><strong>{{ cfg?.servers?.length || 0 }}</strong><small>MSLX 实例</small></article>
      <article class="design-card">
        <span>收 / 发消息</span><strong>{{ status?.stats?.msgsIn || 0 }}</strong>
        <small>指令 {{ status?.stats?.cmds || 0 }} · 绑定 {{ status?.stats?.bindings || 0 }}</small>
      </article>
    </section>

    <!-- 分区切换 -->
    <nav class="section-tabs design-card">
      <button :class="{ active: tab === 'servers' }" @click="tab = 'servers'">服务器</button>
      <button :class="{ active: tab === 'bot' }" @click="tab = 'bot'">机器人设置</button>
      <button :class="{ active: tab === 'bindings' }" @click="tab = 'bindings'">绑定 <b>{{ bindings.length }}</b></button>
      <button :class="{ active: tab === 'logs' }" @click="tab = 'logs'">运行日志</button>
    </nav>

    <!-- 服务器：左列表 + 右详情 -->
    <main v-if="tab === 'servers'" class="workspace">
      <aside class="instance-rail design-card">
        <div class="rail-title">
          <div><span>已接服务器</span><small>{{ cfg?.servers?.length || 0 }} 台 · 点一下切换</small></div>
          <button class="icon-button" title="刷新" @click="refresh">↻</button>
        </div>
        <button
          v-for="(s, i) in cfg?.servers || []"
          :key="s.instanceId"
          class="instance-button"
          :class="{ active: current === i }"
          @click="current = Number(i)"
        >
          <span class="status-dot" :class="status?.servers?.[i]?.running ? 'stopped' : 'running'"></span>
          <span>
            <strong>{{ s.name || ('实例 ' + s.instanceId) }}</strong>
            <small>{{ status?.servers?.[i]?.running ? (status?.servers?.[i]?.players || 0) + ' 人在线' : '离线' }} · #{{ s.instanceId }}</small>
          </span>
          <i>›</i>
        </button>
        <div v-if="!cfg?.servers?.length" class="empty compact">还没接服务器</div>
        <button class="button ghost add-server" @click="addServer">＋ 添加服务器</button>
      </aside>

      <section class="instance-panel design-card">
        <header class="instance-head">
          <div>
            <div class="head-line">
              <h2>{{ liveServer.name || '未选择' }}</h2>
              <span class="status-pill" :class="liveServer.running ? 'running' : 'stopped'">{{ liveServer.running ? '正在运行' : '已停止' }}</span>
            </div>
            <p>实例 #{{ liveServer.instanceId }} · 互通 {{ curSrv?.kookChannel || '未绑定' }} · 通知 {{ curSrv?.noticeChannel || '未绑定' }} · 命令 {{ curSrv?.cmdChannel || '未绑定' }}</p>
          </div>
          <div class="release-badge"><small>在线玩家</small><strong>{{ liveServer.players || 0 }}</strong></div>
        </header>

        <div class="panel-tabs">
          <button :class="{ active: pane === 'wire' }" @click="pane = 'wire'">频道接线</button>
          <button :class="{ active: pane === 'admin' }" @click="pane = 'admin'">玩家与指令</button>
          <button :class="{ active: pane === 'events' }" @click="pane = 'events'">事件播报</button>
          <button :class="{ active: pane === 'push' }" @click="pane = 'push'">定时与告警</button>
        </div>

        <div v-if="!curSrv" class="empty compact">先在左边选一台服务器，或者点「添加服务器」</div>

        <!-- 频道接线 -->
        <div v-else-if="pane === 'wire'" class="content-card">
          <div class="card-heading">
            <div><h3>{{ curSrv.name || ('实例 ' + curSrv.instanceId) }} 的接线</h3><p>一个频道只接一台服，互通 / 通知 / 命令可以分别选不同频道。</p></div>
          </div>
          <div class="form-grid">
            <label><span>MSLX 实例</span>
              <select v-model="curSrv.instanceId">
                <option v-for="o in instanceOptions" :key="o.value" :value="o.value">{{ o.label }}</option>
              </select>
            </label>
            <label><span>显示名（在 KOOK 里叫它什么）</span><input v-model="curSrv.name" placeholder="留空用实例名" /></label>
            <label><span>互通频道</span>
              <select v-model="curSrv.kookChannel">
                <option v-for="o in channelOptions" :key="o.value" :value="o.value">{{ o.label }}</option>
              </select>
            </label>
            <label><span>通知频道</span>
              <select v-model="curSrv.noticeChannel">
                <option v-for="o in channelOptions" :key="o.value" :value="o.value">{{ o.label }}</option>
              </select>
            </label>
            <label><span>命令频道</span>
              <select v-model="curSrv.cmdChannel">
                <option v-for="o in channelOptions" :key="o.value" :value="o.value">{{ o.label }}</option>
              </select>
            </label>
            <label><span>同步码（玩家发「同步码」能查到）</span><input v-model="curSrv.syncCode" placeholder="SYNC-001" /></label>
          </div>
          <div class="action-row">
            <span class="muted-line">权限</span>
            <div>
              <label class="inline-check"><input type="checkbox" v-model="curSrv.chatBridge" /> 聊天互转</label>
              <label class="inline-check"><input type="checkbox" v-model="curSrv.allowCmd" /> 允许控制台命令</label>
            </div>
          </div>
          <div class="action-row">
            <span class="unsaved">改完记得保存</span>
            <div>
              <button class="button ghost" @click="removeServer(current)">移除这台</button>
              <button class="button primary" :disabled="saving" @click="save(true)">保存并重连</button>
            </div>
          </div>
        </div>

        <!-- 玩家与指令 -->
        <div v-else-if="pane === 'admin'" class="content-card">
          <div class="card-heading">
            <div><h3>在线玩家</h3><p>点玩家名可以快速填进下面的表单。</p></div>
            <button class="button ghost" :disabled="!!busy" @click="runAction('list')">刷新列表</button>
          </div>
          <div class="player-chips">
            <button v-for="p in liveServer.playerList || []" :key="p" class="chip" @click="who = p; pane = 'admin'">{{ p }}</button>
            <span v-if="!(liveServer.playerList || []).length" class="muted-line">现在没有玩家在线</span>
          </div>

          <div class="card-heading section-gap">
            <div><h3>玩家管理</h3><p>按钮走的是白名单命令，参数先校验再发到控制台。</p></div>
          </div>
          <div class="form-grid">
            <label><span>玩家名</span><input v-model="who" placeholder="Steve" /></label>
            <label><span>理由（踢 / 封可选）</span><input v-model="reason" placeholder="刷屏 / 作弊…" /></label>
          </div>
          <div class="action-row">
            <span class="muted-line">在线管理</span>
            <div>
              <button class="button ghost" :disabled="!!busy" @click="runAction('kick', who, reason)">踢出</button>
              <button class="button ghost" :disabled="!!busy" @click="runAction('ban', who, reason)">封禁</button>
              <button class="button ghost" :disabled="!!busy" @click="runAction('pardon', who)">解封</button>
            </div>
          </div>
          <div class="action-row">
            <span class="muted-line">白名单</span>
            <div>
              <button class="button ghost" :disabled="!!busy" @click="runAction('whitelist_add', who)">加入</button>
              <button class="button ghost" :disabled="!!busy" @click="runAction('whitelist_remove', who)">移出</button>
              <button class="button ghost" :disabled="!!busy" @click="runAction('whitelist_list')">查看</button>
              <button class="button ghost" :disabled="!!busy" @click="runAction('whitelist_reload')">重载</button>
              <button class="button ghost" :disabled="!!busy" @click="runAction('whitelist_on')">开启白名单</button>
              <button class="button ghost" :disabled="!!busy" @click="runAction('whitelist_off')">关闭白名单</button>
            </div>
          </div>
          <div class="action-row">
            <span class="muted-line">权限（OP）</span>
            <div>
              <button class="button ghost" :disabled="!!busy" @click="runAction('op', who)">设为管理</button>
              <button class="button ghost" :disabled="!!busy" @click="runAction('deop', who)">取消管理</button>
            </div>
          </div>

          <div class="card-heading section-gap">
            <div><h3>玩家操作</h3><p>游戏模式、给物品、传送都用上面填的玩家名。</p></div>
          </div>
          <div class="form-grid">
            <label><span>游戏模式</span>
              <select v-model="mode">
                <option value="survival">生存 survival</option>
                <option value="creative">创造 creative</option>
                <option value="adventure">冒险 adventure</option>
                <option value="spectator">旁观 spectator</option>
              </select>
            </label>
            <label><span>物品 ID</span><input v-model="item" placeholder="minecraft:diamond" /></label>
            <label><span>数量</span><input v-model="itemCount" placeholder="1" /></label>
            <label><span>传送目标（玩家名或 x y z）</span><input v-model="target" placeholder="Steve 或 0 64 0" /></label>
          </div>
          <div class="action-row">
            <span class="muted-line">玩家操作</span>
            <div>
              <button class="button ghost" :disabled="!!busy" @click="runAction('gamemode', who, mode)">切换模式</button>
              <button class="button ghost" :disabled="!!busy" @click="runAction('give', who, item, itemCount)">给物品</button>
              <button class="button ghost" :disabled="!!busy" @click="runAction('tp', who, target)">传送</button>
            </div>
          </div>

          <div class="card-heading section-gap">
            <div><h3>世界与维护</h3><p>时间、天气、保存、公屏公告、TPS。</p></div>
          </div>
          <div class="form-grid">
            <label><span>时间</span>
              <select v-model="timeVal">
                <option value="day">白天 day</option>
                <option value="noon">正午 noon</option>
                <option value="night">夜晚 night</option>
                <option value="midnight">午夜 midnight</option>
              </select>
            </label>
            <label><span>天气</span>
              <select v-model="weatherVal">
                <option value="clear">晴 clear</option>
                <option value="rain">雨 rain</option>
                <option value="thunder">雷雨 thunder</option>
              </select>
            </label>
            <label class="span-2"><span>公屏公告</span><input v-model="sayText" placeholder="今晚 20:00 例行维护" /></label>
          </div>
          <div class="action-row">
            <span class="muted-line">世界与维护</span>
            <div>
              <button class="button ghost" :disabled="!!busy" @click="runAction('time', timeVal)">设置时间</button>
              <button class="button ghost" :disabled="!!busy" @click="runAction('weather', weatherVal)">设置天气</button>
              <button class="button ghost" :disabled="!!busy" @click="runAction('save')">保存世界</button>
              <button class="button ghost" :disabled="!!busy" @click="runAction('say', sayText)">发公告</button>
              <button class="button ghost" :disabled="!!busy" @click="runAction('tps')">看 TPS</button>
            </div>
          </div>

          <div v-if="actionLog.length" class="notice section-gap">
            <div class="log-box inline">
              <div v-for="(a, i) in actionLog" :key="i" class="log-line">
                <span class="log-time">{{ a.t }}</span>
                <span class="log-msg">{{ a.text }}</span>
              </div>
            </div>
          </div>
          <div v-else class="notice section-gap">执行结果会显示在这里。</div>
        </div>

        <!-- 事件播报 -->
        <div v-else-if="pane === 'events'" class="content-card">
          <div class="card-heading">
            <div><h3>事件播报</h3><p>勾上的事件会播报到这台服绑定的频道。</p></div>
          </div>
          <div class="check-grid">
            <label class="check"><input type="checkbox" v-model="curSrv.events.open" /> 开服</label>
            <label class="check"><input type="checkbox" v-model="curSrv.events.close" /> 停服</label>
            <label class="check"><input type="checkbox" v-model="curSrv.events.restart" /> 重启</label>
            <label class="check"><input type="checkbox" v-model="curSrv.events.offline" /> 异常 / 离线</label>
            <label class="check"><input type="checkbox" v-model="curSrv.events.recover" /> 恢复在线</label>
            <label class="check"><input type="checkbox" v-model="curSrv.events.join" /> 玩家加入</label>
            <label class="check"><input type="checkbox" v-model="curSrv.events.quit" /> 玩家离开</label>
            <label class="check"><input type="checkbox" v-model="curSrv.events.death" /> 玩家死亡</label>
            <label class="check"><input type="checkbox" v-model="curSrv.events.count" /> 在线人数变化</label>
          </div>
          <div class="action-row">
            <span class="unsaved">改完记得保存</span>
            <div><button class="button primary" :disabled="saving" @click="save(true)">保存并重连</button></div>
          </div>
        </div>

        <!-- 定时与告警 -->
        <div v-else-if="pane === 'push'" class="content-card">
          <div class="card-heading">
            <div><h3>定时播报</h3><p>每隔几分钟往频道里发一条在线情况，服务器没运行时不发。</p></div>
            <label class="check"><input type="checkbox" v-model="curSrv.broadcast.enabled" /> 启用</label>
          </div>
          <div class="form-grid">
            <label><span>间隔分钟</span><input type="number" v-model.number="curSrv.broadcast.minutes" /></label>
            <label><span>可用占位符</span><input value="{服名} {在线} {玩家} {时间}" disabled /></label>
            <label class="span-2"><span>播报内容</span><input v-model="curSrv.broadcast.text" placeholder="服务器 {服名} 正在运行，当前在线 {在线} 人" /></label>
          </div>

          <div class="card-heading section-gap">
            <div><h3>日志关键词告警</h3><p>日志里出现这些词就播报（忽略大小写），同一个词有冷却时间。</p></div>
            <label class="check"><input type="checkbox" v-model="curSrv.alert.enabled" /> 启用</label>
          </div>
          <div class="form-grid">
            <label class="span-2"><span>关键词（一行一个）</span>
              <textarea v-model="alertTexts[curSrv.instanceId]" rows="4" placeholder="Exception&#10;crash&#10;OutOfMemory"></textarea>
            </label>
            <label><span>同一关键词冷却（分钟）</span><input type="number" v-model.number="curSrv.alert.cooldownMinutes" /></label>
          </div>
          <div class="notice warning">别把「INFO」这类高频词填进去，不然频道里会被刷屏。</div>
          <div class="action-row">
            <span class="unsaved">改完记得保存</span>
            <div><button class="button primary" :disabled="saving" @click="save(true)">保存并重连</button></div>
          </div>
        </div>
      </section>
    </main>

    <!-- 机器人设置 -->
    <main v-else-if="tab === 'bot'" class="single-panel design-card">
      <div class="page-heading">
        <div><span class="eyebrow">CONFIG</span><h2>机器人设置</h2><p>机器人凭证、消息外观、自定义命令与权限。</p></div>
        <button class="button primary" :disabled="saving" @click="save(true)">{{ saving ? '保存中…' : '保存并重连' }}</button>
      </div>

      <div class="content-card inner">
        <div class="form-grid">
          <label><span>机器人 Token（留空表示不改）</span>
            <input v-model="tokenInput" type="password" :placeholder="status?.kook?.hasToken ? ('已配置 ' + (status.kook.tokenMask || '') + '，留空表示不改') : '粘贴 KOOK 机器人 Token'" />
          </label>
          <label><span>服务器 Guild ID</span><input v-model="cfg!.kook.guildId" placeholder="服务器 Guild ID，例如 1234567890123456" /></label>
          <label class="span-2"><span>服主 KOOK ID（逗号分隔，留空不锁权限）</span><input v-model="ownerText" placeholder="用户 ID，多个用逗号分隔" /></label>
          <label><span>消息格式</span>
            <select v-model="cfg!.kook.msgType">
              <option value="card">卡片</option>
              <option value="md">富文本</option>
              <option value="text">纯文字</option>
            </select>
          </label>
          <label><span>卡片外观 · 主题</span>
            <select v-model="cfg!.kook.card.theme">
              <option value="primary">蓝 primary</option>
              <option value="success">绿 success</option>
              <option value="danger">红 danger</option>
              <option value="warning">黄 warning</option>
              <option value="info">青 info</option>
              <option value="secondary">灰 secondary</option>
              <option value="none">无色 none</option>
            </select>
          </label>
          <label><span>卡片外观 · 尺寸</span>
            <select v-model="cfg!.kook.card.size">
              <option value="sm">小 sm</option>
              <option value="lg">大 lg</option>
            </select>
          </label>
          <label class="span-2"><span>卡片标题（可空）</span><input v-model="cfg!.kook.card.title" placeholder="卡片标题（可空）" /></label>
        </div>
        <div class="action-row">
          <span class="muted-line">回复与权限</span>
          <label class="inline-check"><input type="checkbox" v-model="cfg!.kook.customOwnerOnly" /> 自定义命令仅服主可用</label>
        </div>
      </div>

      <div class="content-card inner section-gap">
        <div class="card-heading">
          <div><h3>自定义命令</h3><p>玩家在频道里发触发词，就执行对应的游戏命令。</p></div>
          <button class="button ghost" @click="addCustom">＋ 新增</button>
        </div>
        <div class="custom-list">
          <div v-for="(c, i) in cfg!.kook.customCommands" :key="i" class="custom-item">
            <input v-model="c.name" placeholder="触发词，例如 打卡" />
            <input v-model="c.cmd" placeholder="游戏命令，例如 say 打卡成功" />
            <button class="danger-button" @click="removeCustom(i)">删除</button>
          </div>
          <div v-if="!cfg!.kook.customCommands.length" class="muted-line">还没有自定义命令</div>
        </div>
      </div>

      <div class="action-row">
        <span class="muted-line">配置版本 v{{ APP_VERSION }}</span>
        <div>
          <button class="button ghost" :disabled="saving" @click="save(false)">仅保存</button>
          <button class="button primary" :disabled="saving" @click="save(true)">保存并重连</button>
        </div>
      </div>
    </main>

    <!-- 绑定 -->
    <main v-else-if="tab === 'bindings'" class="single-panel design-card">
      <div class="page-heading">
        <div><span class="eyebrow">KOOK ↔ 游戏名</span><h2>绑定关系</h2><p>玩家在 KOOK 私信机器人发「绑定 游戏名」就能绑上；这里可以撤销。</p></div>
        <button class="button ghost" @click="loadBindings">刷新</button>
      </div>
      <div class="code-grid">
        <article v-for="b in bindings" :key="b.kookId" class="code-card design-card">
          <div class="code-icon">{{ (b.mc || '?').slice(0, 1).toUpperCase() }}</div>
          <div>
            <div class="code-name"><strong>{{ b.mc || '未绑定' }}</strong><span class="enabled">{{ b.kookName || 'KOOK 用户' }}</span></div>
            <p>{{ b.kookId }}</p>
            <small>{{ b.at ? new Date(b.at * 1000).toLocaleString() : '' }}</small>
          </div>
          <div class="code-actions"><button class="danger-button" @click="removeBinding(b.kookId)">解除</button></div>
        </article>
        <div v-if="!bindings.length" class="empty large">
          <div>🔗</div><h3>还没有绑定</h3><p>让玩家在 KOOK 私信机器人发「绑定 他的游戏名」</p>
        </div>
      </div>
    </main>

    <!-- 运行日志 -->
    <main v-else class="single-panel design-card">
      <div class="page-heading">
        <div><span class="eyebrow">LOGS</span><h2>运行日志</h2><p>最新记录，排在最上面的是最新的。</p></div>
      </div>
      <div class="log-box">
        <div v-for="l in logs.slice(-120).reverse()" :key="l.seq" class="log-line">
          <span class="log-time">{{ l.clock }}</span>
          <span class="log-msg" :class="l.level">{{ l.message }}</span>
        </div>
        <div v-if="!logs.length" class="muted-line">还没有日志</div>
      </div>
    </main>
  </div>
</template>

<style scoped src="./kook-theme-light.css"></style>
<style src="./kook-theme-dark.css"></style>

<style scoped>
.kook-state { font-size: 18px !important; }
.kook-state.ok { color: #22a06b; }
.muted-line { color: var(--muted); font-size: 12px; }
.section-gap { margin-top: 24px; }
.add-server { width: 100%; margin-top: 10px; }
.content-card.inner { padding: 20px 0 0; }

.check-grid { display: grid; grid-template-columns: repeat(3, 1fr); gap: 10px; margin-top: 16px; }
.check {
  display: flex; gap: 8px; align-items: center; padding: 9px 12px;
  border: 1px solid var(--line); border-radius: 10px; background: var(--page);
  font-size: 13px; cursor: pointer;
}
.check input, .inline-check input { width: 16px; height: 16px; margin: 0; accent-color: var(--brand); }
.inline-check { display: inline-flex; gap: 7px; align-items: center; margin-left: 12px; color: var(--muted); font-size: 12px; }

.custom-list { display: flex; flex-direction: column; gap: 8px; margin-top: 14px; }
.custom-item { display: grid; grid-template-columns: 200px 1fr auto; gap: 9px; align-items: center; }
.custom-item input {
  height: 36px; padding: 0 11px; border: 1px solid var(--line);
  border-radius: 8px; background: var(--surface); color: var(--text);
}

.player-chips { display: flex; flex-wrap: wrap; gap: 7px; margin-top: 12px; }
.chip {
  padding: 6px 11px; border: 1px solid var(--line); border-radius: 999px;
  background: var(--page); color: var(--text); font-size: 12px; cursor: pointer;
}
.chip:hover { border-color: var(--brand); color: var(--brand); background: var(--brand-light); }

textarea {
  padding: 9px 11px; border: 1px solid var(--line); border-radius: 8px;
  background: var(--surface); color: var(--text); font: inherit; font-size: 13px; resize: vertical;
}

.log-box {
  margin-top: 10px; max-height: 330px; overflow: auto; padding: 10px 12px;
  border: 1px solid var(--line); border-radius: 12px; background: var(--page);
}
.log-box.inline { max-height: 200px; padding: 0; border: 0; background: transparent; }
.log-line { display: flex; gap: 9px; padding: 3px 0; font-size: 12px; line-height: 1.5; }
.log-time { flex: 0 0 62px; color: var(--muted); font-family: ui-monospace, monospace; font-size: 11px; }
.log-msg { flex: 1; white-space: pre-wrap; word-break: break-all; }
.log-msg.warn { color: #e37318; }
.log-msg.error { color: #c62f3a; }
.log-msg.debug { color: var(--muted); }

.span-2 { grid-column: 1 / -1; }
input[disabled] { opacity: .65; }

/* ===== 手机端适配 ===== */
@media (max-width: 760px) {
  .mslx-page.kook-page { padding: 10px 10px 26px; }
  .metrics { grid-template-columns: 1fr 1fr; gap: 9px; }
  .metrics article { padding: 13px 14px; }
  .metrics strong { font-size: 21px; }
  .kook-state { font-size: 15px !important; line-height: 1.4; }
  .section-tabs { width: 100%; overflow-x: auto; -webkit-overflow-scrolling: touch; }
  .section-tabs button { flex: 0 0 auto; padding: 9px 13px; }

  .workspace { grid-template-columns: 1fr; gap: 10px; }
  .instance-rail { display: flex; flex-direction: row; gap: 7px; overflow-x: auto; padding: 9px; }
  .rail-title { min-width: 120px; padding: 4px 6px; }
  .instance-button { min-width: 178px; padding: 10px; }
  .add-server { min-width: 132px; width: auto; margin-top: 0; align-self: center; }

  .instance-head { padding: 15px 16px; gap: 10px; }
  .head-line h2 { font-size: 18px; }
  .instance-head p { max-width: 100%; font-size: 11px; }
  .panel-tabs { overflow-x: auto; padding: 0; -webkit-overflow-scrolling: touch; }
  .panel-tabs button { padding: 13px 12px; font-size: 13px; white-space: nowrap; }

  .content-card, .files-section { padding: 15px; }
  .single-panel { padding: 16px; }
  .form-grid { grid-template-columns: 1fr; gap: 12px; margin-top: 14px; }
  .check-grid { grid-template-columns: 1fr 1fr; gap: 8px; }
  .custom-item { grid-template-columns: 1fr; }

  .action-row { flex-direction: column; align-items: stretch; gap: 9px; margin-top: 14px; }
  .action-row > div { display: flex; flex-wrap: wrap; gap: 8px; }
  .action-row > div .button { flex: 1 1 calc(50% - 8px); min-height: 42px; padding: 0 10px; }
  .inline-check { margin: 0 10px 6px 0; min-height: 28px; }

  .log-box { max-height: 210px; padding: 8px 10px; }
  .log-time { flex-basis: 52px; font-size: 10px; }
  .log-line { font-size: 11px; }

  .code-grid { grid-template-columns: 1fr; }
  .code-card { grid-template-columns: 34px 1fr; row-gap: 8px; }
  .code-card .code-actions { grid-column: 2; justify-self: start; }
  .code-actions .danger-button { min-height: 34px; }

  /* 输入框 16px：手机上不会被强制放大 */
  input, select, textarea { font-size: 16px; }
  .form-grid input, .form-grid select { height: 42px; }
  .button { min-height: 40px; }
}

@media (max-width: 420px) {
  .check-grid { grid-template-columns: 1fr; }
  .action-row > div .button { flex: 1 1 100%; }
}
</style>
