/**
 * Pure roving-tabindex navigation helper for ARIA tablists.
 * Supports ArrowRight, ArrowLeft (wrapping), Home, and End.
 */
export function getNextTabIndex(
  currentIndex: number,
  count: number,
  key: string,
): number | null {
  if (count <= 0) {
    return null;
  }

  const safeCurrent = currentIndex >= 0 && currentIndex < count ? currentIndex : 0;

  switch (key) {
    case 'ArrowRight':
      return (safeCurrent + 1) % count;
    case 'ArrowLeft':
      return (safeCurrent - 1 + count) % count;
    case 'Home':
      return 0;
    case 'End':
      return count - 1;
    default:
      return null;
  }
}

/**
 * Handles keydown events on a role="tablist" container, activating the next tab
 * and moving keyboard focus to its button element.
 */
export function handleTablistKeydown<T extends string>(
  event: KeyboardEvent,
  tabs: readonly T[],
  activeTab: T,
  onSelect: (tab: T) => void,
): void {
  const currentIndex = tabs.indexOf(activeTab);
  const nextIndex = getNextTabIndex(currentIndex, tabs.length, event.key);
  if (nextIndex === null) {
    return;
  }

  event.preventDefault();
  const nextTab = tabs[nextIndex];
  if (nextTab === undefined) {
    return;
  }

  onSelect(nextTab);

  const container = event.currentTarget;
  if (typeof HTMLElement !== 'undefined' && container instanceof HTMLElement) {
    const buttons = container.querySelectorAll<HTMLButtonElement>('[role="tab"]');
    const targetBtn = buttons.item(nextIndex);
    targetBtn?.focus();
    targetBtn?.scrollIntoView?.({ block: 'nearest', inline: 'nearest' });
  }
}
