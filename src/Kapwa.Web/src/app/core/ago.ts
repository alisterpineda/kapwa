import { countText } from './counts';
import { dayAndMonth, formatDate, localDate } from './dates';

const minute = 60_000;
const hour = 60 * minute;

/**
 * How long before `now` something was, by the reader's own clock: "5 minutes ago", "3 hours ago" on the same date or
 * within twelve hours, "Yesterday", and before that the day, with its year when that is another.
 */
export function agoText(iso: string, now: Date): string {
  const then = new Date(iso);
  const past = now.getTime() - then.getTime();
  if (past < minute) {
    return 'Just now';
  }
  if (past < hour) {
    return `${countText(Math.floor(past / minute), 'minute')} ago`;
  }
  const date = localDate(then);
  if (past < 12 * hour || date === localDate(now)) {
    return `${countText(Math.floor(past / hour), 'hour')} ago`;
  }
  if (date === localDate(new Date(now.getFullYear(), now.getMonth(), now.getDate() - 1))) {
    return 'Yesterday';
  }
  return then.getFullYear() === now.getFullYear() ? dayAndMonth(date) : formatDate(date);
}
