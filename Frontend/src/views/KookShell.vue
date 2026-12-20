<script setup lang="ts">
// 渲染错误边界：页面任何一处抛异常都不再让整块区域变黑，
// 而是把错误原文显示出来，方便一眼定位。
import { ref, onErrorCaptured } from 'vue';
import KookPage from './KookPage.vue';

const err = ref<any>(null);

onErrorCaptured((e: any) => {
  err.value = e;
  return false;
});

function detail(e: any) {
  if (!e) return '';
  if (typeof e === 'string') return e;
  return [e.name, e.message, e.stack].filter(Boolean).join('\n');
}
</script>

<template>
  <div class="kook-shell">
    <div v-if="err" class="kook-crash">
      <div class="kook-crash-title">KOOK 面板渲染出错（v1.0.6）</div>
      <div class="kook-crash-tip">把下面这段发给我就能定位：</div>
      <pre class="kook-crash-body">{{ detail(err) }}</pre>
    </div>
    <KookPage v-else />
  </div>
</template>

<style scoped>
.kook-shell {
  padding: 2px;
}
.kook-crash {
  border: 1px solid #ffd4cf;
  background: #fff6f5;
  border-radius: 12px;
  padding: 16px 18px;
  color: #8a2b20;
  font-family: 'Microsoft YaHei', 'PingFang SC', sans-serif;
}
.kook-crash-title {
  font-weight: 700;
  font-size: 15px;
  margin-bottom: 6px;
}
.kook-crash-tip {
  font-size: 12px;
  color: #a35a51;
  margin-bottom: 10px;
}
.kook-crash-body {
  margin: 0;
  padding: 10px 12px;
  background: #fff;
  border: 1px solid #ffe2df;
  border-radius: 8px;
  font-size: 12px;
  line-height: 1.6;
  white-space: pre-wrap;
  word-break: break-all;
  max-height: 320px;
  overflow: auto;
}
</style>
