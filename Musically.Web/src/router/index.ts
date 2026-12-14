import {
  createMemoryHistory,
  createRouter,
  createWebHistory,
  type RouteRecordRaw,
} from 'vue-router';
import HomeView from '@/views/HomeView.vue';
import HostView from '@/views/HostView.vue';
import PlayerView from '@/views/PlayerView.vue';
import ProfileView from '@/views/ProfileView.vue';
import ReplayView from '@/views/ReplayView.vue';
import StageView from '@/views/StageView.vue';

export const routes: RouteRecordRaw[] = [
  {
    path: '/',
    name: 'home',
    component: HomeView,
  },
  {
    path: '/host/:roomCode?',
    name: 'host',
    component: HostView,
  },
  {
    path: '/stage/:roomCode',
    name: 'stage',
    component: StageView,
    meta: { hideNavbar: true },
  },
  {
    path: '/play/:roomCode?',
    name: 'play',
    component: PlayerView,
  },
  {
    path: '/replay/:roomCode',
    name: 'replay',
    component: ReplayView,
  },
  {
    path: '/profile',
    name: 'profile',
    component: ProfileView,
  },
  {
    path: '/:pathMatch(.*)*',
    redirect: '/',
  },
];

const router = createRouter({
  history:
    typeof window !== 'undefined'
      ? createWebHistory(import.meta.env.BASE_URL)
      : createMemoryHistory(import.meta.env.BASE_URL),
  routes,
});

export default router;
