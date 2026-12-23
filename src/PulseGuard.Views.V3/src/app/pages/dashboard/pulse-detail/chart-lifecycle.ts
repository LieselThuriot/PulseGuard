import { DestroyRef, inject } from '@angular/core';

export interface ChartRenderScheduler {
  /** Coalesces multiple render requests into a single requestAnimationFrame callback. */
  schedule(): void;
  /** Starts observing `element` for resize events, replacing any previous observation. */
  observeResize(element: Element | null | undefined): void;
}

/**
 * Creates a render scheduler backed by `requestAnimationFrame` coalescing and an
 * optional `ResizeObserver`, automatically cleaned up via `DestroyRef`.
 * Must be called in an injection context (e.g. field initializer or constructor).
 */
export function createChartRenderScheduler(render: () => void): ChartRenderScheduler {
  const destroyRef = inject(DestroyRef);
  let frameId: number | null = null;
  let resizeObserver: ResizeObserver | null = null;
  let observedElement: Element | null = null;

  const schedule = (): void => {
    if (frameId !== null) cancelAnimationFrame(frameId);
    frameId = requestAnimationFrame(() => {
      frameId = null;
      render();
    });
  };

  const observeResize = (element: Element | null | undefined): void => {
    const target = element ?? null;
    if (target === observedElement) return;
    resizeObserver?.disconnect();
    observedElement = target;
    if (target && typeof ResizeObserver !== 'undefined') {
      resizeObserver = new ResizeObserver(() => schedule());
      resizeObserver.observe(target);
    } else {
      resizeObserver = null;
    }
  };

  destroyRef.onDestroy(() => {
    resizeObserver?.disconnect();
    resizeObserver = null;
    observedElement = null;
    if (frameId !== null) {
      cancelAnimationFrame(frameId);
      frameId = null;
    }
  });

  return { schedule, observeResize };
}
