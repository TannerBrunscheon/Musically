import { computed, getCurrentInstance, type Ref } from 'vue';

export function useReplayNavigation(resolveCode: () => string | null | undefined) {
  const router = getCurrentInstance()?.appContext.config.globalProperties.$router as
    | { push: (to: string) => Promise<unknown> }
    | undefined;

  const replayCode = computed(() => resolveCode()?.trim().toUpperCase() || '');
  const replayHref = computed(() =>
    replayCode.value ? `/replay/${encodeURIComponent(replayCode.value)}` : '',
  );

  function openReplay(): void {
    if (router && replayHref.value) {
      void router.push(replayHref.value);
    }
  }

  return { replayCode, replayHref, openReplay };
}

export type ReplayRoomCodeRef = Readonly<Ref<string | null | undefined>>;
