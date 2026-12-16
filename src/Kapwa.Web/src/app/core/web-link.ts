import { Component, computed, input } from '@angular/core';

const webAddressPattern = /^https?:\/\//i;

/** The trimmed text when it is a web address (starts with http:// or https://, in any letter case), otherwise null. */
export function webAddress(text: string | null | undefined): string | null {
  const trimmed = text?.trim() ?? '';
  return webAddressPattern.test(trimmed) ? trimmed : null;
}

/** Compact hostname label ("example.org ↗") for a web address, or null when the text is not a valid web address. */
export function webHostLabel(text: string | null | undefined): string | null {
  const href = webAddress(text);
  if (!href) {
    return null;
  }
  try {
    return `${new URL(href).hostname.replace(/^www\./, '')} ↗`;
  } catch {
    return null;
  }
}

/** A stored URL: a link when it is a web address, plain text when it is anything else, nothing when blank. */
@Component({
  selector: 'app-web-link',
  template: `
    @if (address(); as href) {
      <a
        class="hover:text-foreground underline decoration-border underline-offset-4 hover:decoration-foreground"
        [class.break-all]="!label()"
        [attr.href]="href"
        [attr.title]="label() ? href : null"
        target="_blank"
        rel="noopener noreferrer"
        >{{ label() || href }}</a
      >
    } @else if (plain(); as text) {
      <span class="break-all">{{ text }}</span>
    }
  `,
})
export class WebLink {
  readonly url = input.required<string | null | undefined>();
  /** Optional short link text (e.g. "↗") when showing the raw URL inline would clutter a compact header. */
  readonly label = input<string | null>(null);

  protected readonly address = computed(() => webAddress(this.url()));
  protected readonly plain = computed(() => (this.address() === null ? (this.url()?.trim() ?? '') : ''));
}
