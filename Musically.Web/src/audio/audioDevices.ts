import type { AudioOutputDeviceOption } from '@/types/game';

export type SinkSelectableAudioElement = {
  setSinkId?: (sinkId: string) => Promise<void>;
};

/**
 * Returns true when the current browser supports `HTMLMediaElement.setSinkId` hardware speaker routing.
 */
export function supportsHtml5AudioOutputSelection(): boolean {
  if (typeof HTMLMediaElement === 'undefined') {
    return false;
  }
  return (
    typeof (HTMLMediaElement.prototype as unknown as SinkSelectableAudioElement).setSinkId ===
    'function'
  );
}

/**
 * Enumerates available audio output devices on supported browsers, returning an empty list when unavailable.
 */
export async function enumerateAudioOutputDevices(): Promise<AudioOutputDeviceOption[]> {
  if (
    !supportsHtml5AudioOutputSelection() ||
    typeof navigator === 'undefined' ||
    typeof navigator.mediaDevices?.enumerateDevices !== 'function'
  ) {
    return [];
  }

  try {
    const devices = await navigator.mediaDevices.enumerateDevices();
    const outputs = devices.filter((device) => device.kind === 'audiooutput');
    return outputs.map((device, index) => ({
      deviceId: device.deviceId || 'default',
      label:
        device.label?.trim() ||
        (device.deviceId === 'default' || index === 0
          ? 'System Default Speaker'
          : `Speaker ${index + 1}`),
    }));
  } catch {
    return [];
  }
}
