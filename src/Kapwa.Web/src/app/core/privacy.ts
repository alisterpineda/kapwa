/**
 * What a save says about whether a record is private: the switch when it was turned, and nothing when it was left as the
 * record was opened, so a save from an old page never takes the privacy off a record that was made private since.
 */
export function turnedPrivacy(isPrivate: boolean, opened: boolean): { isPrivate?: boolean } {
  return isPrivate === opened ? {} : { isPrivate };
}
