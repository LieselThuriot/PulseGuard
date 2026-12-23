import { EnvironmentInjector, createEnvironmentInjector } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { vi } from 'vitest';
import { createChartRenderScheduler } from './chart-lifecycle';

class FakeResizeObserver {
  static instances: FakeResizeObserver[] = [];
  readonly observe = vi.fn();
  readonly disconnect = vi.fn();

  constructor(readonly callback: () => void) {
    FakeResizeObserver.instances.push(this);
  }

  trigger(): void {
    this.callback();
  }
}

describe('createChartRenderScheduler', () => {
  let frameCallbacks: Map<number, FrameRequestCallback>;
  let nextFrameId: number;
  let render: ReturnType<typeof vi.fn<() => void>>;
  let injector: EnvironmentInjector;

  function flushFrames(): void {
    const pending = [...frameCallbacks.entries()];
    frameCallbacks.clear();
    for (const [, cb] of pending) cb(0);
  }

  function create(): ReturnType<typeof createChartRenderScheduler> {
    return injector.runInContext(() => createChartRenderScheduler(render));
  }

  beforeEach(() => {
    frameCallbacks = new Map();
    nextFrameId = 1;
    render = vi.fn<() => void>();
    FakeResizeObserver.instances = [];

    vi.stubGlobal('requestAnimationFrame', vi.fn((cb: FrameRequestCallback) => {
      const id = nextFrameId++;
      frameCallbacks.set(id, cb);
      return id;
    }));
    vi.stubGlobal('cancelAnimationFrame', vi.fn((id: number) => {
      frameCallbacks.delete(id);
    }));
    vi.stubGlobal('ResizeObserver', FakeResizeObserver);

    TestBed.configureTestingModule({});
    injector = createEnvironmentInjector([], TestBed.inject(EnvironmentInjector));
  });

  afterEach(() => {
    vi.unstubAllGlobals();
  });

  describe('schedule', () => {
    it('should not render until a frame fires', () => {
      const scheduler = create();

      scheduler.schedule();

      expect(render).not.toHaveBeenCalled();
      flushFrames();
      expect(render).toHaveBeenCalledTimes(1);
    });

    it('should coalesce multiple schedule calls into a single frame render', () => {
      const scheduler = create();

      scheduler.schedule();
      scheduler.schedule();
      scheduler.schedule();

      expect(requestAnimationFrame).toHaveBeenCalledTimes(3);
      expect(cancelAnimationFrame).toHaveBeenCalledTimes(2);
      expect(frameCallbacks.size).toBe(1);
      flushFrames();
      expect(render).toHaveBeenCalledTimes(1);
    });

    it('should schedule a new frame after the previous one has rendered', () => {
      const scheduler = create();

      scheduler.schedule();
      flushFrames();
      scheduler.schedule();
      flushFrames();

      expect(render).toHaveBeenCalledTimes(2);
    });
  });

  describe('observeResize', () => {
    it('should observe the given element and schedule a render on resize', () => {
      const scheduler = create();
      const element = document.createElement('div');

      scheduler.observeResize(element);

      expect(FakeResizeObserver.instances).toHaveLength(1);
      expect(FakeResizeObserver.instances[0].observe).toHaveBeenCalledWith(element);

      FakeResizeObserver.instances[0].trigger();
      flushFrames();
      expect(render).toHaveBeenCalledTimes(1);
    });

    it('should ignore repeated calls for the same element', () => {
      const scheduler = create();
      const element = document.createElement('div');

      scheduler.observeResize(element);
      scheduler.observeResize(element);

      expect(FakeResizeObserver.instances).toHaveLength(1);
      expect(FakeResizeObserver.instances[0].disconnect).not.toHaveBeenCalled();
    });

    it('should disconnect the previous observer when the element is replaced', () => {
      const scheduler = create();
      const first = document.createElement('div');
      const second = document.createElement('div');

      scheduler.observeResize(first);
      scheduler.observeResize(second);

      const [firstObserver, secondObserver] = FakeResizeObserver.instances;
      expect(firstObserver.disconnect).toHaveBeenCalledTimes(1);
      expect(secondObserver.observe).toHaveBeenCalledWith(second);
      expect(secondObserver.disconnect).not.toHaveBeenCalled();
    });

    it('should disconnect and stop observing when the element is cleared', () => {
      const scheduler = create();

      scheduler.observeResize(document.createElement('div'));
      scheduler.observeResize(null);
      scheduler.observeResize(undefined);

      expect(FakeResizeObserver.instances[0].disconnect).toHaveBeenCalledTimes(1);
      expect(FakeResizeObserver.instances).toHaveLength(1);
    });

    it('should not create an observer when ResizeObserver is unavailable', () => {
      vi.stubGlobal('ResizeObserver', undefined);
      const scheduler = create();

      expect(() => scheduler.observeResize(document.createElement('div'))).not.toThrow();
      expect(FakeResizeObserver.instances).toHaveLength(0);
    });
  });

  describe('DestroyRef cleanup', () => {
    it('should disconnect the observer and cancel a pending frame on destroy', () => {
      const scheduler = create();
      scheduler.observeResize(document.createElement('div'));
      scheduler.schedule();

      injector.destroy();

      expect(FakeResizeObserver.instances[0].disconnect).toHaveBeenCalled();
      expect(cancelAnimationFrame).toHaveBeenCalled();
      expect(frameCallbacks.size).toBe(0);
      expect(render).not.toHaveBeenCalled();
    });
  });
});

