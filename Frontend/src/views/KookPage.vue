<script setup lang="ts">
import { ref, onMounted, onUnmounted, computed } from 'vue';
import { Card, Button, Input, Select, MessagePlugin, Radio, RadioGroup, Checkbox, Space } from 'tdesign-vue-next';

const API = '/api/plugin/mslx-plugin-kajiuli-kook/kook';

// 每次改前端都要同步这里 + csproj + MSLXPluginEntry.cs + pluginEntry.ts，
// 页面上显示出来，方便一眼确认浏览器加载的是不是新包。
const APP_VERSION = '1.0.8';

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
    pcl: { baseUrl: '', botSecret: '' },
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
    pcl: { ...base.pcl, ...(raw.pcl || {}) },
    servers: Array.isArray(raw.servers) ? raw.servers : [],
  };
}

const saving = ref(false);
const status = ref<any>({ kook: {}, stats: {}, servers: [] });
const cfg = ref<any>(emptyCfg());
const instances = ref<{ id: number; name: string; running: boolean }[]>([]);
const channels = ref<{ id: string; name: string }[]>([]);
const logs = ref<any[]>([]);
const tokenInput = ref('');
const ownerText = ref('');
const lastSeq = ref(0);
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
    ownerText.value = (cfg.value.kook.ownerIds || []).join(',');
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

function addServer() {
  if (!cfg.value) return;
  cfg.value.servers.push({
    instanceId: 0, name: '', kookChannel: '', noticeChannel: '', cmdChannel: '',
    syncCode: '', chatBridge: true, allowCmd: true, offlineMinutes: 10, restartWindow: 300,
    events: { open: true, close: true, restart: false, offline: true, recover: false, join: false, quit: false, death: false, count: false },
  });
}

function removeServer(i: any) {
  cfg.value?.servers.splice(i, 1);
}

async function save(restart = true) {
  if (!cfg.value) return;
  saving.value = true;
  try {
    cfg.value.kook.ownerIds = ownerText.value.split(/[,，\s]+/).map(s => s.trim()).filter(Boolean);
    await api('/config', {
      method: 'POST',
      body: JSON.stringify({ config: cfg.value, token: tokenInput.value, restartGateway: restart }),
    });
    tokenInput.value = '';
    MessagePlugin.success('已保存');
    await loadAll();
    await loadLogs();
  } catch (e: any) {
    MessagePlugin.error(e.message);
  } finally {
    saving.value = false;
  }
}

async function restartGateway() {
  try {
    await api('/gateway/restart', { method: 'POST' });
    MessagePlugin.success('正在重连 KOOK');
    setTimeout(loadAll, 1500);
  } catch (e: any) {
    MessagePlugin.error(e.message);
  }
}

async function sendTest() {
  try {
    const r = await api('/test', { method: 'POST', body: JSON.stringify({}) });
    MessagePlugin.success('已发到频道 ' + r.channel);
  } catch (e: any) {
    MessagePlugin.error(e.message);
  }
}

const statusText = computed(() => {
  const s = status.value?.kook?.status;
  return s === 'online' ? '在线' : s === 'connecting' ? '连接中' : s === 'error' ? '出错' : '未连接';
});
const pillClass = computed(() => {
  const s = status.value?.kook?.status;
  return s === 'online' ? 'online' : s === 'error' ? 'error' : s === 'connecting' ? 'connecting' : 'off';
});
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
  await loadChannels();
  await loadLogs();
  timer = setInterval(() => { loadLogs(); api('/status').then(s => (status.value = s)).catch(() => {}); }, 3000);
});
onUnmounted(() => { if (timer) clearInterval(timer); });
</script>

<template>
  <div class="mslx-page">
    <Card :bordered="true" class="block">
      <template #title>
        <span class="card-head">KOOK 连接<span class="ver">v{{ APP_VERSION }}</span></span>
      </template>
      <div class="row">
        <span class="pill" :class="pillClass">{{ statusText }}</span>
        <span v-if="status.kook?.selfName" class="muted">机器人：{{ status.kook.selfName }}（{{ status.kook.selfId }}）</span>
        <span v-if="status.kook?.error" class="err">{{ status.kook.error }}</span>
        <span class="spacer"></span>
        <Space>
          <Button size="small" @click="restartGateway">重连 KOOK</Button>
          <Button size="small" theme="primary" variant="outline" @click="sendTest">发一条测试消息</Button>
        </Space>
      </div>
      <div class="grid2">
        <div class="field">
          <label>机器人 Token</label>
          <Input v-model="tokenInput" :placeholder="status.kook?.hasToken ? ('已配置 ' + (status.kook.tokenMask || '') + '，留空表示不改') : '粘贴 KOOK 机器人 Token'" />
        </div>
        <div class="field">
          <label>服务器 Guild ID</label>
          <Input v-model="cfg.kook.guildId" placeholder="服务器 Guild ID，例如 1234567890123456" />
        </div>
        <div class="field">
          <label>服主 KOOK ID（逗号分隔，留空不锁权限）</label>
          <Input v-model="ownerText" placeholder="用户 ID，多个用逗号分隔" />
        </div>
        <div class="field">
          <label>消息格式</label>
          <RadioGroup v-model="cfg.kook.msgType">
            <Radio value="card">卡片</Radio>
            <Radio value="md">富文本</Radio>
            <Radio value="text">纯文字</Radio>
          </RadioGroup>
        </div>
      </div>
      <div class="row card-style">
        <span class="muted">卡片外观</span>
        <Select v-model="cfg.kook.card.theme" :options="[
          { label: '蓝 primary', value: 'primary' }, { label: '绿 success', value: 'success' },
          { label: '红 danger', value: 'danger' }, { label: '黄 warning', value: 'warning' },
          { label: '青 info', value: 'info' }, { label: '灰 secondary', value: 'secondary' },
          { label: '无色 none', value: 'none' }]" style="width: 150px" />
        <Select v-model="cfg.kook.card.size" :options="[
          { label: '小 sm', value: 'sm' }, { label: '大 lg', value: 'lg' }]" style="width: 110px" />
        <Input v-model="cfg.kook.card.title" placeholder="卡片标题（可空）" style="width: 200px" />
      </div>
    </Card>

    <Card title="服务器与频道" :bordered="true" class="block">
      <div class="muted small">每台服三个频道：互通（聊天互转）、通知（开服停服/绑定提示，只留机器人消息）、命令（不带前缀直接发命令）。</div>
      <div v-for="(s, i) in cfg.servers" :key="i" class="srv">
        <div class="row srv-head">
          <Select v-model="s.instanceId" :options="instanceOptions" placeholder="选择 MSLX 实例" style="width: 240px" />
          <Input v-model="s.name" placeholder="在 KOOK 里显示的名字（留空用实例名）" style="width: 260px" />
          <span v-if="status.servers?.find((x: any) => x.instanceId === s.instanceId)?.running" class="pill count">
            在线 {{ status.servers.find((x: any) => x.instanceId === s.instanceId).players }} 人
          </span>
          <span class="spacer"></span>
          <Button size="small" theme="danger" variant="text" @click="removeServer(i)">删除</Button>
        </div>
        <div class="grid3">
          <div class="field">
            <label>互通频道</label>
            <Select v-model="s.kookChannel" :options="channelOptions" filterable clearable placeholder="频道 ID" />
          </div>
          <div class="field">
            <label>通知频道</label>
            <Select v-model="s.noticeChannel" :options="channelOptions" filterable clearable placeholder="频道 ID" />
          </div>
          <div class="field">
            <label>命令频道</label>
            <Select v-model="s.cmdChannel" :options="channelOptions" filterable clearable placeholder="频道 ID" />
          </div>
          <div class="field">
            <label>同步码</label>
            <Input v-model="s.syncCode" placeholder="玩家发「同步码」能查到" />
          </div>
          <div class="field">
            <label>开关</label>
            <Space>
              <Checkbox v-model:checked="s.chatBridge">聊天互转</Checkbox>
              <Checkbox v-model:checked="s.allowCmd">允许控制台命令</Checkbox>
            </Space>
          </div>
        </div>
        <div class="row">
          <span class="muted small">播报哪些：</span>
          <Checkbox v-model:checked="s.events.open">开服</Checkbox>
          <Checkbox v-model:checked="s.events.close">停服</Checkbox>
          <Checkbox v-model:checked="s.events.restart">重启</Checkbox>
          <Checkbox v-model:checked="s.events.offline">异常/离线</Checkbox>
          <Checkbox v-model:checked="s.events.join">玩家进服</Checkbox>
          <Checkbox v-model:checked="s.events.quit">玩家离开</Checkbox>
          <Checkbox v-model:checked="s.events.death">死亡</Checkbox>
          <Checkbox v-model:checked="s.events.count">人数变化</Checkbox>
        </div>
      </div>
      <div class="row">
        <Button size="small" variant="outline" @click="addServer">+ 添加服务器</Button>
        <span class="spacer"></span>
        <Space>
          <Button size="small" @click="loadChannels">重新拉频道</Button>
          <Button size="small" theme="primary" :loading="saving" @click="save(true)">保存并重连</Button>
        </Space>
      </div>
    </Card>

    <Card title="爱发电领奖" :bordered="true" class="block">
      <div class="muted small">玩家私信机器人订单号，插件去你的站点校验后发角色。一个订单号只能用一次。</div>
      <div class="grid2">
        <div class="field">
          <label>校验站点地址</label>
          <Input v-model="cfg.pcl.baseUrl" placeholder="https://pcl.example.com" />
        </div>
        <div class="field">
          <label>机器人密钥（X-Bot-Secret）</label>
          <Input v-model="cfg.pcl.botSecret" placeholder="和站点里配的一致" />
        </div>
      </div>
    </Card>

    <Card title="运行日志" :bordered="true" class="block">
      <div class="logs">
        <div v-for="l in logs" :key="l.seq" :class="['logline', l.level]">
          <span class="clock">{{ l.clock }}</span> {{ l.message }}
        </div>
        <div v-if="!logs.length" class="muted">还没有日志</div>
      </div>
    </Card>
  </div>
</template>

<style scoped>
/* ===== 主题变量（与 kajiuli 模板一致；暗色由独立非 scoped 块覆盖） ===== */
.mslx-page {
  --brand: #2a6fd6;
  --brand-light: #e3f1ff;
  --surface: #ffffff;
  --page: #f7fbff;
  --text: #14304d;
  --muted: #5f7c99;
  --line: #c9dff5;
  position: relative;
  display: flex;
  flex-direction: column;
  gap: 14px;
  padding: 6px 4px 12px;
  color: var(--text);
  font-family: 'Microsoft YaHei', 'PingFang SC', 'Hiragino Sans GB', sans-serif;
}

.card-head { display: inline-flex; align-items: baseline; gap: 8px; }
.ver { font-size: 11px; font-weight: 400; color: var(--muted); letter-spacing: 0.02em; }

/* 卡片块 */
.block {
  position: relative;
  background: var(--surface);
  border: 1px solid var(--line);
  border-radius: 16px;
  box-shadow: 0 8px 24px rgba(42, 111, 214, 0.07);
  overflow: hidden;
}
.block :deep(.t-card__header) { border-bottom: none; padding-bottom: 2px; }
.block :deep(.t-card__title) {
  position: relative;
  padding-left: 13px;
  font-weight: 700;
  font-size: 16px;
  color: var(--text);
}
.block :deep(.t-card__title)::before {
  content: '';
  position: absolute;
  left: 0;
  top: 50%;
  transform: translateY(-50%);
  width: 4px;
  height: 17px;
  border-radius: 2px;
  background: var(--brand);
}
.block :deep(.t-card__body) { padding-top: 10px; }

.row { display: flex; align-items: center; gap: 10px; flex-wrap: wrap; margin: 8px 0; }
.spacer { flex: 1; }
.grid2 { display: grid; grid-template-columns: repeat(auto-fit, minmax(260px, 1fr)); gap: 12px 18px; margin-top: 8px; }
.grid3 { display: grid; grid-template-columns: repeat(auto-fit, minmax(220px, 1fr)); gap: 12px 18px; margin: 8px 0; }
.field { display: flex; flex-direction: column; gap: 5px; }
.field label { font-size: 12px; color: var(--muted); letter-spacing: 0.2px; }
.muted { color: var(--muted); }
.small { font-size: 12px; }
.err { color: #c0392b; font-size: 12px; }

/* 状态胶囊 */
.pill {
  display: inline-flex;
  align-items: center;
  gap: 5px;
  padding: 3px 12px;
  border-radius: 999px;
  font-size: 12px;
  font-weight: 600;
  line-height: 20px;
  background: var(--brand-light);
  color: var(--brand);
}
.pill::before { content: ''; width: 6px; height: 6px; border-radius: 50%; background: currentColor; }
.pill.online { background: var(--brand-light); color: var(--brand); }
.pill.connecting { background: #ffefb0; color: #8a6d1f; }
.pill.error { background: #ffe8e6; color: #c0392b; }
.pill.off { background: var(--page); color: var(--muted); }
.pill.count { background: var(--brand-light); color: var(--brand); }

/* 服务器条目 */
.srv {
  border: 1px solid var(--brand-light);
  border-radius: 12px;
  padding: 12px 14px;
  margin: 12px 0;
  background: linear-gradient(100deg, var(--page) 0%, var(--surface) 62%);
}
.srv-head { margin-top: 0; }
.card-style { margin-top: 12px; }

/* 日志 */
.logs {
  max-height: 330px;
  overflow: auto;
  font-family: ui-monospace, 'Cascadia Mono', Consolas, monospace;
  font-size: 12px;
  line-height: 1.75;
  background: var(--page);
  border: 1px solid var(--brand-light);
  border-radius: 12px;
  padding: 10px 12px;
  color: var(--text);
}
.logline.warn { color: #8a6d1f; }
.logline.error { color: #c0392b; }
.clock { color: var(--muted); margin-right: 6px; }

/* TDesign 组件贴合主题 */
.block :deep(.t-button--theme-primary) { border-radius: 999px; box-shadow: 0 4px 12px rgba(42, 111, 214, 0.22); }
.block :deep(.t-button--variant-outline) { border-radius: 999px; border-color: var(--line); color: var(--brand); }
.block :deep(.t-input), .block :deep(.t-select), .block :deep(.t-input-number) { border-radius: 10px; }
.block :deep(.t-input:hover), .block :deep(.t-select:hover) { border-color: var(--line); }
.block :deep(.t-input--focused), .block :deep(.t-is-focused) { border-color: var(--brand); box-shadow: 0 0 0 2px var(--brand-light); }
</style>

/* ===== 暗色模式（跟随宿主 [theme-mode=dark]；独立不加 scoped，避免选择器被编译改坏） ===== */
<style>
[theme-mode='dark'] .mslx-page {
  --brand: #4f9bff;
  --brand-light: #1e2b40;
  --surface: #1b2230;
  --page: #141a24;
  --text: #e6edf6;
  --muted: #93a6bf;
  --line: #2c374a;
  color: var(--text);
}

[theme-mode='dark'] .mslx-page .block {
  background: var(--surface);
  border-color: var(--line);
  box-shadow: 0 8px 24px rgba(0, 0, 0, 0.35);
}
[theme-mode='dark'] .mslx-page .block .t-card__title { color: var(--text); }

[theme-mode='dark'] .mslx-page .field label,
[theme-mode='dark'] .mslx-page .muted,
[theme-mode='dark'] .mslx-page .clock { color: var(--muted); }

[theme-mode='dark'] .mslx-page .srv {
  background: linear-gradient(100deg, #161d2a 0%, var(--surface) 62%);
  border-color: var(--line);
}
[theme-mode='dark'] .mslx-page .logs {
  background: var(--page);
  border-color: var(--line);
  color: var(--text);
}

/* 状态胶囊暗色 */
[theme-mode='dark'] .mslx-page .pill.online,
[theme-mode='dark'] .mslx-page .pill.count { background: var(--brand-light); color: #6fb0ff; }
[theme-mode='dark'] .mslx-page .pill.off { background: var(--page); color: var(--muted); }
[theme-mode='dark'] .mslx-page .pill.connecting { background: #332c17; color: #ffd979; }
[theme-mode='dark'] .mslx-page .pill.error { background: #3a1b20; color: #ff8d96; }

/* TDesign 输入 / 下拉暗色 */
[theme-mode='dark'] .mslx-page .t-input__inner,
[theme-mode='dark'] .mslx-page .t-select__single,
[theme-mode='dark'] .mslx-page .t-input-number__wrap {
  background: var(--page);
  border-color: var(--line);
  color: var(--text);
}
[theme-mode='dark'] .mslx-page .t-input__placeholder,
[theme-mode='dark'] .mslx-page .t-select__placeholder { color: #5f7288; }
[theme-mode='dark'] .mslx-page .t-button--variant-outline { border-color: var(--line); color: #6fb0ff; }
[theme-mode='dark'] .mslx-page .t-checkbox__label,
[theme-mode='dark'] .mslx-page .t-radio__label { color: var(--text); }
</style>
