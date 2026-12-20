// 本地预览入口：把 KookPage 直接挂到页面上，用来在没有宿主的情况下检查渲染和主题。
// 只在开发时用，不会打进插件产物（插件入口是 src/pluginEntry.ts）。
import { createApp } from 'vue';
import TDesign from 'tdesign-vue-next';
import 'tdesign-vue-next/es/style/index.css';
import KookPage from './views/KookPage.vue';

createApp(KookPage).use(TDesign).mount('#app');
