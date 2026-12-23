import { ComponentFixture, TestBed } from '@angular/core/testing';
import { signal } from '@angular/core';
import { Subject } from 'rxjs';
import { vi } from 'vitest';
import { LivePulseComponent } from './live-pulse.component';
import { EventService } from '../../../../services/event.service';
import { PulseEventInfo } from '../../../../models/pulse-event.model';
import { PulseStates } from '../../../../models/pulse-states.enum';
import { LIVE_PULSE_MAX_POINTS, MAX_EVENT_BUFFER } from '../../../../constants';

describe('LivePulseComponent', () => {
  let fixture: ComponentFixture<LivePulseComponent>;
  let component: LivePulseComponent;
  let eventSubject: Subject<PulseEventInfo>;
  let connectedSignal: ReturnType<typeof signal<boolean>>;
  let mockEventService: {
    event$: ReturnType<Subject<PulseEventInfo>['asObservable']>;
    events: ReturnType<typeof signal<PulseEventInfo[]>>;
    connected: ReturnType<typeof signal<boolean>>;
    connectAll: ReturnType<typeof vi.fn>;
    connectApplication: ReturnType<typeof vi.fn>;
    disconnect: ReturnType<typeof vi.fn>;
  };

  function createEvent(id: string, elapsedMilliseconds: number, state = PulseStates.Healthy): PulseEventInfo {
    return {
      id,
      group: 'Prod',
      name: `Service-${id}`,
      state,
      creation: '2026-01-01T00:00:00Z',
      elapsedMilliseconds,
    };
  }

  beforeEach(async () => {
    eventSubject = new Subject<PulseEventInfo>();
    connectedSignal = signal(false);
    mockEventService = {
      event$: eventSubject.asObservable(),
      events: signal<PulseEventInfo[]>([]),
      connected: connectedSignal,
      connectAll: vi.fn(),
      connectApplication: vi.fn(),
      disconnect: vi.fn(),
    };

    await TestBed.configureTestingModule({
      imports: [LivePulseComponent],
      providers: [{ provide: EventService, useValue: mockEventService }],
    }).compileComponents();
  });

  function initComponent(pulseId: string, overlayIds: string[] = []): void {
    fixture = TestBed.createComponent(LivePulseComponent);
    component = fixture.componentInstance;
    fixture.componentRef.setInput('pulseId', pulseId);
    fixture.componentRef.setInput('overlayIds', overlayIds);
    fixture.detectChanges();
  }

  it('should connect to single application when no overlays are set', () => {
    initComponent('pulse-1');
    expect(mockEventService.connectApplication).toHaveBeenCalledWith('pulse-1');
    expect(mockEventService.connectAll).not.toHaveBeenCalled();
  });

  it('should connect to all events and filter by pulseId and overlayIds when overlays are set', () => {
    initComponent('pulse-1', ['overlay-1']);
    expect(mockEventService.connectAll).toHaveBeenCalled();

    eventSubject.next(createEvent('pulse-1', 120));
    eventSubject.next(createEvent('other-pulse', 200));
    eventSubject.next(createEvent('overlay-1', 150));

    expect(component.points().map((p) => p.pulseId)).toEqual(['pulse-1', 'overlay-1']);
  });

  it('should continue receiving points reactively beyond 1,000 events without polling', () => {
    initComponent('pulse-1');

    const total = MAX_EVENT_BUFFER + 50;
    for (let i = 0; i < total; i++) {
      eventSubject.next(createEvent('pulse-1', i));
    }

    const pts = component.points();
    expect(pts).toHaveLength(LIVE_PULSE_MAX_POINTS);
    expect(pts[pts.length - 1].elapsedMs).toBe(total - 1);
    expect(component.connected()).toBe(true);
  });

  it('should sync connected state from EventService and disconnect on destroy', () => {
    initComponent('pulse-1');
    expect(component.connected()).toBe(false);

    connectedSignal.set(true);
    fixture.detectChanges();
    expect(component.connected()).toBe(true);

    connectedSignal.set(false);
    fixture.detectChanges();
    expect(component.connected()).toBe(false);

    fixture.destroy();
    expect(mockEventService.disconnect).toHaveBeenCalled();

    eventSubject.next(createEvent('pulse-1', 50));
    expect(component.points()).toHaveLength(0);
  });
});
