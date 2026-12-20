import { defineConfig } from 'vite';
import vue from '@vitejs/plugin-vue';
import UnoCSS from 'unocss/vite';

// 只用于本地预览 KookPage 的渲染效果：不把 vue/tdesign 外部化，
// 并把 /api 代理到本机 MSLX 守护进程（带 API Key），这样页面拿到的是真实数据。
// 启动前先设环境变量：$env:MSLX_API_KEY = '<守护进程 Config.json 里的 apiKey>'
const apiKey = process.env.MSLX_API_KEY || '';
const daemon = process.env.MSLX_DAEMON || 'http://127.0.0.1:1027';

export default defineConfig({
  plugins: [
    vue({ template: { compilerOptions: { hoistStatic: false } } }),
    UnoCSS({ mode: 'vue-scoped' }),
  ],
  server: {
    port: 5199,
    strictPort: true,
    proxy: {
      '/api': {
        target: daemon,
        changeOrigin: true,
        headers: apiKey ? { 'X-Api-Key': apiKey } : {},
      },
    },
  },
});
