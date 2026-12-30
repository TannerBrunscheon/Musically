import {
  createMemoryHistory,
  createRouter,
  createWebHistory,
  type RouteLocationNormalizedLoaded,
  type RouteRecordRaw,
} from 'vue-router';
import HomeView from '@/views/HomeView.vue';
import HostView from '@/views/HostView.vue';
import LeagueDetailView from '@/views/LeagueDetailView.vue';
import LeagueInviteView from '@/views/LeagueInviteView.vue';
import LeagueManageView from '@/views/LeagueManageView.vue';
import LeaguesView from '@/views/LeaguesView.vue';
import PlayerView from '@/views/PlayerView.vue';
import ProfileView from '@/views/ProfileView.vue';
import ReplayView from '@/views/ReplayView.vue';
import StageView from '@/views/StageView.vue';

const DEFAULT_DOCUMENT_TITLE = 'Musically — Real-Time Musical Trivia';

export const routes: RouteRecordRaw[] = [
  {
    path: '/',
    name: 'home',
    component: HomeView,
    meta: { title: 'Home' },
  },
  {
    path: '/host/:roomCode?',
    name: 'host',
    component: HostView,
    meta: { title: 'Host Console' },
  },
  {
    path: '/stage/:roomCode',
    name: 'stage',
    component: StageView,
    meta: { hideNavbar: true, title: 'Stage Display' },
  },
  {
    path: '/play/:roomCode?',
    name: 'play',
    component: PlayerView,
    meta: { title: 'Play' },
  },
  {
    path: '/replay/:roomCode',
    name: 'replay',
    component: ReplayView,
    meta: { title: 'Game Replay' },
  },
  {
    path: '/profile',
    name: 'profile',
    component: ProfileView,
    meta: { title: 'Profile' },
  },
  {
    path: '/leagues',
    name: 'leagues',
    component: LeaguesView,
    meta: { title: 'Leagues' },
  },
  {
    path: '/leagues/invite',
    name: 'league-invite',
    component: LeagueInviteView,
    meta: { title: 'League Invite' },
  },
  {
    path: '/leagues/:slug',
    name: 'league-detail',
    component: LeagueDetailView,
    meta: { title: 'League' },
  },
  {
    path: '/leagues/:slug/manage',
    name: 'league-manage',
    component: LeagueManageView,
    meta: { title: 'Manage League' },
  },
  {
    path: '/:pathMatch(.*)*',
    redirect: '/',
  },
];

export function resolveRouteDocumentTitle(
  to: Pick<RouteLocationNormalizedLoaded, 'name' | 'params' | 'meta'>,
): string {
  const rawRoomCode = to.params?.roomCode;
  const roomCode = typeof rawRoomCode === 'string' ? rawRoomCode.trim().toUpperCase() : '';

  if (to.name === 'home') {
    return DEFAULT_DOCUMENT_TITLE;
  }

  if (roomCode) {
    if (to.name === 'play') return `Room ${roomCode} | Musically`;
    if (to.name === 'host') return `Host Room ${roomCode} | Musically`;
    if (to.name === 'stage') return `Stage Room ${roomCode} | Musically`;
    if (to.name === 'replay') return `Replay ${roomCode} | Musically`;
  }

  const baseTitle = typeof to.meta?.title === 'string' ? to.meta.title.trim() : '';
  return baseTitle ? `${baseTitle} | Musically` : DEFAULT_DOCUMENT_TITLE;
}

const router = createRouter({
  history:
    typeof window !== 'undefined'
      ? createWebHistory(import.meta.env.BASE_URL)
      : createMemoryHistory(import.meta.env.BASE_URL),
  routes,
});

router.afterEach((to) => {
  if (typeof document !== 'undefined') {
    document.title = resolveRouteDocumentTitle(to);
  }
});

export default router;
