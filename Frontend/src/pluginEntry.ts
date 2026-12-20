import KookShell from './views/KookShell.vue';
import './style.css';

// 一级菜单 Kajiuli，下面挂插件的各个页面（当前只有 KOOK 互通）。
// 官方文档「新增一级和二级菜单」的写法：父路由 HOST_LAYOUT + children。
// 二级菜单的 meta 不能加 hidden，否则侧边栏只显示一级、看不到二级。
//
// 注意：宿主按 /plugins/{插件id}/{version}/mslx-plugin-entry.js 取前端资源，
// 所以每次改前端都必须同时改这里的 version，否则浏览器会继续用缓存的旧包。
export const pluginConfig = {
  name: 'KajiuliKookPlugin',
  version: '1.0.6',

  routes: [
    {
      path: '/kajiuli',
      name: 'KajiuliBase',
      component: 'HOST_LAYOUT',
      meta: { title: 'Kajiuli', icon: 'app', roleCode: ['admin', 'user'] },
      children: [
        {
          path: 'kook',
          name: 'KajiuliKook',
          component: KookShell,
          meta: { title: 'KOOK 互通', icon: 'chat', roleCode: ['admin', 'user'] },
        },
      ],
    },
  ],

  extensions: [],
};
