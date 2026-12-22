import { onScopeDispose, shallowRef } from 'vue';

export const MOBILE_BREAKPOINT_PX = 768;
export const KEYBOARD_OPEN_HEIGHT_RATIO = 0.78;

/**
 * Determines whether a mobile soft keyboard is likely open by comparing
 * the visual viewport height to the layout window height.
 */
export function isKeyboardViewportOpen(visualHeight: number, windowHeight: number): boolean {
  if (!Number.isFinite(visualHeight) || !Number.isFinite(windowHeight) || windowHeight <= 0) {
    return false;
  }
  return visualHeight < windowHeight * KEYBOARD_OPEN_HEIGHT_RATIO;
}

/**
 * Tracks mobile viewport width (< 768px) and soft-keyboard visibility via VisualViewport
 * so active-play screens can compact vertical chrome while typing without fixed-position drift.
 */
export function useMobileViewport() {
  const isMobile = shallowRef(
    typeof window !== 'undefined' ? window.innerWidth < MOBILE_BREAKPOINT_PX : false,
  );
  const isKeyboardOpen = shallowRef(false);

  function update(): void {
    if (typeof window === 'undefined') {
      return;
    }
    const mobile = window.innerWidth < MOBILE_BREAKPOINT_PX;
    isMobile.value = mobile;

    const vvHeight = window.visualViewport?.height ?? window.innerHeight;
    isKeyboardOpen.value = mobile && isKeyboardViewportOpen(vvHeight, window.innerHeight);
  }

  if (typeof window !== 'undefined') {
    update();
    window.addEventListener('resize', update, { passive: true });
    window.visualViewport?.addEventListener('resize', update, { passive: true });

    onScopeDispose(() => {
      window.removeEventListener('resize', update);
      window.visualViewport?.removeEventListener('resize', update);
    });
  }

  return {
    isMobile,
    isKeyboardOpen,
  };
}
