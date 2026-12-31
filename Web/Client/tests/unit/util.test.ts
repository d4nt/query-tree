// Unit tests for the shared helpers (src/lib/util.ts).
import { test } from 'node:test';
import assert from 'node:assert/strict';
import { isDateType, isTimeOfDayType } from '../../src/lib/util.ts';

test('time-of-day types are told apart from dates and timestamps', () => {
  // As introspection reports them (PostgreSQL, SQL Server / MySQL, Snowflake), and with a precision.
  for (const type of ['time without time zone', 'time with time zone', 'time', 'TIME', 'timetz', 'time(7)', 'time(6) without time zone']) {
    assert.equal(isTimeOfDayType(type), true, type);
    assert.equal(isDateType(type), true, type);
  }
  for (const type of [
    'date', 'datetime', 'datetime2', 'smalldatetime', 'datetimeoffset', 'timestamp',
    'timestamp without time zone', 'timestamp with time zone', 'timestamp(6) with time zone', 'TIMESTAMP_NTZ', 'TIMESTAMP_TZ',
  ]) {
    assert.equal(isTimeOfDayType(type), false, type);
    assert.equal(isDateType(type), true, type);
  }
  for (const type of ['interval', 'int', 'varchar', '', undefined]) assert.equal(isTimeOfDayType(type), false, String(type));
});
