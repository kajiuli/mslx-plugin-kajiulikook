import KookShell from './views/KookShell.vue';
import './style.css';

// 侧边栏归组交给 mslx-plugin-kajiuli-menu：它扫描所有 id 以 mslx-plugin-kajiuli 开头的
// 已启用插件，import 入口、拍平路由树，统一生成侧边栏的「Kajiuli」一级菜单。
// 所以这里不自己声明一级菜单，只留一个 hidden 的页面路由：
//   - 侧边栏不占位置（不会和 menu 插件撞出第二个「Kajiuli」）
//   - 页面仍然注册，/kajiuli-kook 可直接访问
//   - 顶层和子路由都带 meta.title，menu 插件的 collectPages 能收集到标题与路径
//
// 注意：宿主按 /plugins/{插件id}/{version}/mslx-plugin-entry.js 取前端资源，
// 所以每次改前端都必须同时改这里的 version，否则浏览器会继续用缓存的旧包。
export const pluginConfig = {
  name: 'KajiuliKookPlugin',
  version: '1.0.9',

  routes: [
    {
      path: '/kajiuli-kook',
      name: 'KajiuliKookBase',
      component: 'HOST_LAYOUT',
      meta: { title: 'KOOK Bot', icon: 'chat', hidden: true, roleCode: ['admin', 'user'] },
      children: [
        {
          path: '',
          name: 'KajiuliKook',
          component: KookShell,
          meta: { title: 'KOOK Bot', icon: 'chat', hidden: true, roleCode: ['admin', 'user'] },
        },
      ],
    },
  ],

  extensions: [],
};
