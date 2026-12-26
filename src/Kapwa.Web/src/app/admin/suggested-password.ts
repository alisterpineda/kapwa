/**
 * The words a suggested password is made of: common ones that are easy to say, spell and type. None sounds like another
 * word, is spelled differently in another country, or is mostly known as a name. There are 256, so that a random byte
 * picks each as often as any other.
 */
export const suggestedWords: readonly string[] = [
  'acorn', 'album', 'almond', 'anchor', 'apple', 'apron', 'arrow', 'atlas', 'badge', 'bagel', 'baker', 'bamboo',
  'banana', 'banjo', 'barn', 'basket', 'beacon', 'beaver', 'bench', 'bike', 'birch', 'bison', 'bloom', 'boat', 'book',
  'bottle', 'branch', 'brass', 'breeze', 'brick', 'bridge', 'broom', 'brush', 'bubble', 'bucket', 'button', 'cabin',
  'cactus', 'camel', 'candle', 'canoe', 'cargo', 'carpet', 'carton', 'castle', 'celery', 'chalk', 'chart', 'cinema',
  'circle', 'clock', 'clover', 'coffee', 'comet', 'copper', 'cotton', 'crane', 'crayon', 'crown', 'cube', 'dance',
  'desk', 'diary', 'dinner', 'donkey', 'dragon', 'dream', 'drum', 'eagle', 'earth', 'easel', 'echo', 'elbow', 'engine',
  'fabric', 'falcon', 'farm', 'feast', 'fence', 'fiddle', 'finch', 'flag', 'flame', 'flask', 'flute', 'foam', 'folder',
  'forest', 'fossil', 'frost', 'fruit', 'fudge', 'galaxy', 'garden', 'garlic', 'gecko', 'glass', 'globe', 'glove',
  'goat', 'grape', 'grove', 'guitar', 'hammer', 'harp', 'helmet', 'hill', 'hockey', 'honey', 'hotel', 'house', 'igloo',
  'island', 'jacket', 'jelly', 'jigsaw', 'jungle', 'kayak', 'kennel', 'kettle', 'kitten', 'kiwi', 'koala', 'ladder',
  'lagoon', 'lake', 'lamp', 'lemon', 'lentil', 'lilac', 'lion', 'lizard', 'lobby', 'lotus', 'lunch', 'magnet', 'mango',
  'maple', 'marble', 'market', 'meadow', 'melon', 'meteor', 'mirror', 'mitten', 'mocha', 'monkey', 'moss', 'muffin',
  'museum', 'napkin', 'nectar', 'needle', 'nest', 'noodle', 'north', 'nutmeg', 'oasis', 'ocean', 'onion', 'orange',
  'orbit', 'orchid', 'otter', 'oven', 'paddle', 'paper', 'parade', 'parcel', 'parrot', 'pastel', 'path', 'peanut',
  'pebble', 'pencil', 'pepper', 'piano', 'picnic', 'pillow', 'pilot', 'pine', 'planet', 'pocket', 'poem', 'pollen',
  'pond', 'potato', 'puzzle', 'quill', 'quilt', 'rabbit', 'radio', 'raft', 'ribbon', 'ridge', 'river', 'rocket', 'roof',
  'rope', 'saddle', 'salad', 'satin', 'scarf', 'school', 'scroll', 'shelf', 'shell', 'silver', 'sketch', 'smile',
  'sofa', 'spark', 'spoon', 'spring', 'spruce', 'stable', 'stamp', 'statue', 'stone', 'storm', 'stream', 'sunset',
  'swan', 'table', 'tablet', 'tango', 'teapot', 'temple', 'tennis', 'ticket', 'tiger', 'toast', 'tomato', 'torch',
  'tower', 'trail', 'travel', 'trophy', 'tulip', 'tunnel', 'turtle', 'valley', 'velvet', 'violin', 'waffle', 'wagon',
  'walnut', 'water', 'window', 'winter', 'wizard', 'wolf', 'wool', 'yellow', 'zebra', 'zipper',
];

/** A password of five random words, which is easy to pass on and one of 2^40. */
export function suggestPassword(): string {
  const bytes = crypto.getRandomValues(new Uint8Array(5));
  return Array.from(bytes, (byte) => suggestedWords[byte]).join(' ');
}
