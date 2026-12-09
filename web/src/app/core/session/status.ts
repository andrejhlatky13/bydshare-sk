import { LinkState } from '../net/packet-socket';

export type StatusTone = 'info' | 'warn' | 'error' | 'ok';

export interface StatusView {
  /** One big, friendly line. */
  headline: string;
  /** Optional second line with the next thing the user can do. */
  detail: string;
  /** Show a spinner. */
  busy: boolean;
  tone: StatusTone;
  /** Offer the single "try again" action. */
  canRetry: boolean;
  /** Offer "Zobraziť tu": take the phone over from another receiver / another window. */
  canTakeOver?: boolean;
}

export interface StatusInput {
  link: LinkState;
  /** Consecutive failed connection attempts. */
  failures: number;
  /** A Config packet has arrived: the phone is streaming. */
  configured: boolean;
  /** The browser can decode video at all. */
  supported: boolean;
  /** The phone refused us: it is mirroring to another screen. */
  busy?: boolean;
  /** Another tab of this browser owns the connection. */
  otherTab?: boolean;
}

/** Failures after which we stop saying "just wait" and start giving hints. */
export const HINT_AFTER_FAILURES = 3;
export const RETRY_AFTER_FAILURES = 2;

/** Turns connection state into short, friendly Arabic copy for the waiting screen. */
export function describeStatus(s: StatusInput): StatusView {
  if (!s.supported) {
    return {
      headline: 'Tento prehliadač nepodporuje prehrávanie videa',
      detail: 'Skús novší prehliadač Chrome alebo použi aplikáciu BYD Share Screen',
      busy: false,
      tone: 'error',
      canRetry: false,
    };
  }
  if (s.configured) return { headline: '', detail: '', busy: false, tone: 'ok', canRetry: false };
  if (s.otherTab) {
    return {
      headline: 'Otvorené v inom okne',
      detail: 'Toto okno sa nepripája, aby nerušilo to druhé',
      busy: false,
      tone: 'info',
      canRetry: false,
      canTakeOver: true,
    };
  }
  if (s.busy) {
    return {
      headline: 'Mobil sa zobrazuje na inej obrazovke',
      detail: 'Skúša to znova samo, alebo ťukni pre zobrazenie tu',
      busy: false,
      tone: 'warn',
      canRetry: false,
      canTakeOver: true,
    };
  }

  const hint = s.failures >= HINT_AFTER_FAILURES;
  switch (s.link) {
    case 'open':
      return {
        headline: 'Čakám na súhlas v mobile – ťukni na upozornenie v mobile',
        detail: 'Povoľ snímanie obrazovky, aby sa začalo zrkadlenie',
        busy: true,
        tone: 'info',
        canRetry: false,
      };
    case 'waiting':
      return {
        headline: 'Čakám na mobil…',
        detail: hint ? 'Skontroluj, či je v mobile zapnutý hotspot a otvorený BydShare' : 'Pripojí sa samo',
        busy: true,
        tone: hint ? 'warn' : 'info',
        canRetry: s.failures >= RETRY_AFTER_FAILURES,
      };
    case 'connecting':
      return {
        headline: 'Pripájam sa k mobilu…',
        detail: hint ? 'Skontroluj, či je auto pripojené k hotspotu mobilu' : '',
        busy: true,
        tone: hint ? 'warn' : 'info',
        canRetry: false,
      };
    default:
      return { headline: 'Pripravuje sa…', detail: '', busy: true, tone: 'info', canRetry: false };
  }
}
