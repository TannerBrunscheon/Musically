export class FakeAudioElement {
  src = '';
  preload = '';
  volume = 1;
  muted = false;
  paused = true;
  currentTime = 0;
  readyState = 1;
  error: { message: string } | null = null;
  volumeHistory: number[] = [];
  playCalls = 0;
  pauseCalls = 0;
  loadCalls = 0;
  private readonly listeners = new Map<string, Set<() => void>>();

  constructor() {
    let internalVolume = 1;
    Object.defineProperty(this, 'volume', {
      get: () => internalVolume,
      set: (value: number) => {
        internalVolume = value;
        this.volumeHistory.push(value);
      },
      configurable: true,
      enumerable: true,
    });
  }

  getAttribute(name: string): string | null {
    return name === 'src' && this.src ? this.src : null;
  }

  removeAttribute(name: string): void {
    if (name === 'src') {
      this.src = '';
    }
  }

  addEventListener(event: string, listener: () => void): void {
    let set = this.listeners.get(event);
    if (!set) {
      set = new Set();
      this.listeners.set(event, set);
    }
    set.add(listener);
  }

  removeEventListener(event: string, listener: () => void): void {
    this.listeners.get(event)?.delete(listener);
  }

  emit(event: string): void {
    for (const listener of Array.from(this.listeners.get(event) ?? [])) {
      listener();
    }
  }

  load(): void {
    this.loadCalls += 1;
  }

  async play(): Promise<void> {
    this.playCalls += 1;
    this.paused = false;
  }

  pause(): void {
    this.pauseCalls += 1;
    this.paused = true;
  }
}
