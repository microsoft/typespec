/** An immutable numeric value that preserves precision beyond JavaScript's `number` range. */
export interface Numeric {
  /**
   * Convert to a JavaScript number, returning null when a finite conversion loses precision.
   * Throws on overflow to infinity. Use {@link Numeric.toString} to retain the precise value without conversion.
   */
  asNumber(): number | null;
  /** Convert an integer to a signed bigint, or return null for a fractional value. */
  asBigInt(): bigint | null;
  /** Format a base-10 value without exponential notation. */
  toString(): string;
  /** Compare normalized digits and exponent; unlike ordering comparisons, this does not compare signs. */
  equals(value: Numeric): boolean;
  /** Test strict greater-than ordering without converting to a JavaScript number. */
  gt(value: Numeric): boolean;
  /** Test strict less-than ordering without converting to a JavaScript number. */
  lt(value: Numeric): boolean;
  /** Test greater-than-or-equal ordering without converting to a JavaScript number. */
  gte(value: Numeric): boolean;
  /** Test less-than-or-equal ordering without converting to a JavaScript number. */
  lte(value: Numeric): boolean;

  /** Whether the value has no fractional component, regardless of its source notation. */
  readonly isInteger: boolean;

  /** @internal */
  readonly [InternalDataSym]: InternalData;
}

/** @internal */
interface InternalData {
  /** Digits as a big int */
  readonly n: bigint;
  /** Exponent */
  readonly e: number;
  /** Number of decimal digits */
  readonly d: number;
  /** Sign */
  readonly s: 1 | -1;
}

export class InvalidNumericError extends Error {
  readonly code = "InvalidNumeric";
}

/** @internal */
export const InternalDataSym = Symbol.for("NumericInternalData");

/**
 * Check if the given arg is a Numeric
 */
export function isNumeric(arg: unknown): arg is Numeric {
  return typeof arg === "object" && arg !== null && InternalDataSym in arg;
}

/**
 * Represent any possible numeric value
 */
export function Numeric(stringValue: string): Numeric {
  if (new.target) {
    throw new Error("Numeric is not a constructor");
  }
  const data = parse(stringValue);

  const isInteger = data.d === 0;
  const obj = {
    [InternalDataSym]: data,
    isInteger,
  };
  // We are explicitly not using a class here due to version mismatch between the compiler and the runtime that could happen and break instanceof checks.
  const numeric = setTypedProptotype(obj, NumericPrototype);
  return Object.freeze(numeric);
}

function setTypedProptotype<T extends object, P extends object>(obj: T, prototype: P): T & P {
  Object.setPrototypeOf(obj, prototype);
  return obj as any;
}

function parse(original: string): InternalData {
  const sign = original[0] === "-" ? -1 : 1;
  const stringValue = original.replace(/^[+-]/, "");

  try {
    if (/^0[box]/i.test(stringValue)) {
      const n = BigInt(stringValue);
      return { n, e: n.toString().length, s: sign, d: 0 };
    }

    // Digits are optional as the scanner already reported an error for literals like `1e` or `1.`,
    // but an exponent needs a digit before it.
    const match = stringValue.match(/^(?!\.?e)(\d*)\.?(\d*)(?:e([+-]?\d*))?$/i);
    if (match === null) {
      throw new InvalidNumericError(`Invalid numeric value: ${original}`);
    }

    // The value is `digits / 10^decimal`.
    const [, integer, fraction, exponent] = match;
    let digits = integer + fraction;
    let decimal = fraction.length - (Number(exponent) || 0);
    if (decimal < 0) {
      digits += "0".repeat(-decimal); // add remaining zeros for cases like 3e30
      decimal = 0;
    }
    // Remove trailing zeros after the decimal point so the same value always has the same data.
    while (decimal > 0 && digits.endsWith("0")) {
      digits = digits.slice(0, -1);
      decimal--;
    }

    const n = BigInt(digits);
    return n === 0n
      ? { n, e: 0, s: sign, d: 0 }
      : { n, e: n.toString().length - decimal, s: sign, d: decimal };
  } catch {
    throw new InvalidNumericError(`Invalid numeric value: ${original}`);
  }
}

function stringify(value: InternalData): string {
  if (value.n === 0n) return "0";

  const n = value.n.toString();
  const sign = value.s === -1 ? "-" : "";
  const int = value.e <= 0 ? "0" : n.slice(0, value.e);
  const decimal = value.e < n.length ? "." + n.slice(-value.d).padStart(value.d, "0") : "";
  return sign + int + decimal;
}
const equals = (a: InternalData, b: InternalData) => a.n === b.n && a.e === b.e;

const compare = (a: InternalData, b: InternalData): 0 | 1 | -1 => {
  // Zero has no meaningful exponent or sign, so handle it before comparing those.
  if ((a.n === 0n) !== (b.n === 0n)) {
    return a.n === 0n ? ((-1 * b.s) as any) : a.s;
  }
  if (a.s < b.s) {
    return -1;
  } else if (a.s > b.s) {
    return 1;
  }
  const neg = a.s;
  if (a.e < b.e) {
    return (-1 * neg) as any;
  } else if (a.e > b.e) {
    return (1 * neg) as any;
  }

  let aN = a.n;
  let bN = b.n;

  if (a.d < b.d) {
    aN *= 10n ** BigInt(b.d - a.d);
  } else {
    bN *= 10n ** BigInt(a.d - b.d);
  }
  if (aN < bN) return (-1 * neg) as any;
  if (aN > bN) return (1 * neg) as any;
  return 0;
};

const NumericPrototype = {
  toString: function (this: Numeric) {
    return stringify(this[InternalDataSym]);
  },
  asNumber: function (this: Numeric) {
    const num = Number(stringify(this[InternalDataSym]));
    return equals(this[InternalDataSym], Numeric(num.toString())[InternalDataSym]) ? num : null;
  },
  asBigInt: function (this: Numeric) {
    if (!this.isInteger) {
      return null;
    }

    const { s, n } = this[InternalDataSym];
    return BigInt(s) * n;
  },
  equals: function (this: Numeric, other: Numeric) {
    return equals(this[InternalDataSym], other[InternalDataSym]);
  },
  lt: function (this: Numeric, other: Numeric) {
    return compare(this[InternalDataSym], other[InternalDataSym]) === -1;
  },
  lte: function (this: Numeric, other: Numeric) {
    return compare(this[InternalDataSym], other[InternalDataSym]) <= 0;
  },
  gt: function (this: Numeric, other: Numeric) {
    return compare(this[InternalDataSym], other[InternalDataSym]) === 1;
  },
  gte: function (this: Numeric, other: Numeric) {
    return compare(this[InternalDataSym], other[InternalDataSym]) >= 0;
  },
};
NumericPrototype.toString = function (this: Numeric) {
  return stringify(this[InternalDataSym]);
};
