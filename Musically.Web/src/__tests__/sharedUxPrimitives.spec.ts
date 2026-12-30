import { describe, expect, it } from 'vitest';
import { createSSRApp, h } from 'vue';
import { renderToString } from 'vue/server-renderer';
import SegmentedControl from '@/components/shared/SegmentedControl.vue';
import UnsavedChangesBar from '@/components/shared/UnsavedChangesBar.vue';

describe('Shared UX Primitives (#191-s1)', () => {
  it('renders SegmentedControl with role="group", aria-pressed, and disabled state', async () => {
    const html = await renderToString(
      createSSRApp({
        render: () =>
          h(SegmentedControl<'solo' | 'teams'>, {
            modelValue: 'teams',
            ariaLabel: 'Competition Format',
            idPrefix: 'format',
            options: [
              { value: 'solo', label: 'Solo League' },
              { value: 'teams', label: 'Team League', description: 'Compete as teams' },
            ],
          }),
      }),
    );

    expect(html).toContain('role="group"');
    expect(html).toContain('aria-label="Competition Format"');
    expect(html).toContain('id="format-0"');
    expect(html).toContain('id="format-1"');
    expect(html).toContain('Solo League');
    expect(html).toContain('Team League');
    expect(html).toContain('title="Compete as teams"');
    expect(html).toMatch(/id="format-0"[^>]*aria-pressed="false"/);
    expect(html).toMatch(/id="format-1"[^>]*aria-pressed="true"/);

    const disabledHtml = await renderToString(
      createSSRApp({
        render: () =>
          h(SegmentedControl<'a' | 'b'>, {
            modelValue: 'a',
            ariaLabel: 'Choices',
            disabled: true,
            options: [
              { value: 'a', label: 'A' },
              { value: 'b', label: 'B' },
            ],
          }),
      }),
    );
    expect(disabledHtml).toContain('disabled');
  });

  it('renders UnsavedChangesBar only when changeCount > 0 with proper pluralization', async () => {
    const emptyHtml = await renderToString(
      createSSRApp({
        render: () => h(UnsavedChangesBar, { changeCount: 0 }),
      }),
    );
    expect(emptyHtml).not.toContain('unsaved change');

    const singleHtml = await renderToString(
      createSSRApp({
        render: () =>
          h(UnsavedChangesBar, {
            changeCount: 1,
            ariaLabel: 'Unsaved league settings',
          }),
      }),
    );
    expect(singleHtml).toContain('1 unsaved change');
    expect(singleHtml).not.toContain('1 unsaved changes');
    expect(singleHtml).toContain('aria-label="Unsaved league settings"');
    expect(singleHtml).toContain('Discard');
    expect(singleHtml).toContain('Save Changes');

    const multiHtml = await renderToString(
      createSSRApp({
        render: () =>
          h(UnsavedChangesBar, {
            changeCount: 3,
            busy: true,
          }),
      }),
    );
    expect(multiHtml).toContain('3 unsaved changes');
    expect(multiHtml).toContain('ms-spinner');
  });
});
