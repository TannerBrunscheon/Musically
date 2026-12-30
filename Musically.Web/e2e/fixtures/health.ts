import { expect, type Page } from '@playwright/test';

export interface HealthTracker {
  consoleErrors: string[];
  pageErrors: string[];
  serverErrors: string[];
  assertClean: () => void;
}

/**
 * Attaches listeners to fail on any console.error, uncaught pageerror, or HTTP >= 500 response.
 */
export function attachHealthTracker(
  page: Page,
  options: { ignoreConsolePatterns?: RegExp[] } = {},
): HealthTracker {
  const consoleErrors: string[] = [];
  const pageErrors: string[] = [];
  const serverErrors: string[] = [];
  const ignore = options.ignoreConsolePatterns ?? [];

  page.on('console', (msg) => {
    if (msg.type() !== 'error') {
      return;
    }
    const text = msg.text();
    if (ignore.some((pattern) => pattern.test(text))) {
      return;
    }
    consoleErrors.push(text);
  });

  page.on('pageerror', (err) => {
    pageErrors.push(err.message);
  });

  page.on('response', (res) => {
    if (res.status() >= 500) {
      serverErrors.push(`${res.status()} ${res.url()}`);
    }
  });

  return {
    consoleErrors,
    pageErrors,
    serverErrors,
    assertClean: () => {
      expect(serverErrors, `Unexpected HTTP >= 500 responses:\n${serverErrors.join('\n')}`).toEqual([]);
      expect(pageErrors, `Unexpected uncaught page errors:\n${pageErrors.join('\n')}`).toEqual([]);
      expect(consoleErrors, `Unexpected console.error messages:\n${consoleErrors.join('\n')}`).toEqual([]);
    },
  };
}

export interface ContrastViolation {
  tag: string;
  text: string;
  ratio: number;
  required: number;
  fg: string;
  bg: string;
}

/**
 * Computes WCAG 2.2 relative luminance contrast on visible text elements against
 * their effective ancestor background color to catch dark-on-dark regressions.
 */
export async function assertDarkModeContrast(page: Page, routeLabel: string): Promise<void> {
  const violations = await page.evaluate<ContrastViolation[]>(() => {
    function parseRgba(color: string): [number, number, number, number] | null {
      const match = color.match(/rgba?\((\d+),\s*(\d+),\s*(\d+)(?:,\s*([\d.]+))?\)/);
      if (!match) {
        return null;
      }
      return [
        Number(match[1]),
        Number(match[2]),
        Number(match[3]),
        match[4] === undefined ? 1 : Number(match[4]),
      ];
    }

    function relativeLuminance(r: number, g: number, b: number): number {
      const toLinear = (c: number) => {
        const s = c / 255;
        return s <= 0.03928 ? s / 12.92 : ((s + 0.055) / 1.055) ** 2.4;
      };
      return 0.2126 * toLinear(r) + 0.7152 * toLinear(g) + 0.0722 * toLinear(b);
    }

    function contrastRatio(
      fg: [number, number, number],
      bg: [number, number, number],
    ): number {
      const l1 = relativeLuminance(fg[0], fg[1], fg[2]);
      const l2 = relativeLuminance(bg[0], bg[1], bg[2]);
      const lighter = Math.max(l1, l2);
      const darker = Math.min(l1, l2);
      return (lighter + 0.05) / (darker + 0.05);
    }

    function effectiveBackground(el: Element): [number, number, number] {
      let current: Element | null = el;
      while (current) {
        const parsed = parseRgba(getComputedStyle(current).backgroundColor);
        if (parsed && parsed[3] >= 0.85) {
          return [parsed[0], parsed[1], parsed[2]];
        }
        current = current.parentElement;
      }
      // Fallback: Bootstrap dark root background (#212529)
      return [33, 37, 41];
    }

    const candidates = Array.from(
      document.querySelectorAll('h1, h2, h3, h4, h5, label, p, a, button, th, td, .badge, .ms-badge'),
    );

    const issues: ContrastViolation[] = [];
    for (const el of candidates) {
      const rect = el.getBoundingClientRect();
      if (rect.width === 0 || rect.height === 0) {
        continue;
      }
      const style = getComputedStyle(el);
      if (style.visibility === 'hidden' || style.display === 'none' || Number(style.opacity) < 0.5) {
        continue;
      }
      // Skip disabled controls where reduced contrast is intentional
      if ((el as HTMLButtonElement).disabled || el.getAttribute('aria-disabled') === 'true') {
        continue;
      }
      const directText = Array.from(el.childNodes)
        .filter((n) => n.nodeType === Node.TEXT_NODE)
        .map((n) => n.textContent?.trim() ?? '')
        .join(' ')
        .trim();
      if (!directText) {
        continue;
      }

      const fgParsed = parseRgba(style.color);
      if (!fgParsed || fgParsed[3] < 0.5) {
        continue;
      }

      const bg = effectiveBackground(el);
      const ratio = contrastRatio([fgParsed[0], fgParsed[1], fgParsed[2]], bg);
      const fontSize = Number.parseFloat(style.fontSize) || 16;
      const fontWeight = Number.parseInt(style.fontWeight, 10) || 400;
      const isLarge = fontSize >= 24 || (fontSize >= 18.66 && fontWeight >= 700);
      const required = isLarge ? 3.0 : 4.5;

      if (ratio < required) {
        issues.push({
          tag: el.tagName.toLowerCase(),
          text: directText.slice(0, 48),
          ratio: Number(ratio.toFixed(2)),
          required,
          fg: style.color,
          bg: `rgb(${bg[0]}, ${bg[1]}, ${bg[2]})`,
        });
      }
    }
    return issues;
  });

  expect(
    violations,
    `Dark-mode contrast violations on ${routeLabel}:\n${violations
      .map((v) => `  <${v.tag}> "${v.text}" ratio=${v.ratio} (< ${v.required}) fg=${v.fg} bg=${v.bg}`)
      .join('\n')}`,
  ).toEqual([]);
}
