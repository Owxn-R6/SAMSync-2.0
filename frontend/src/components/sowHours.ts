/** 7.5 hours is one consultant day. */
export const asDays = (hours: number) => +(hours / 7.5).toFixed(2);
export const daysText = (hours: number) => `${+hours.toFixed(2)} h (${asDays(hours)} ${asDays(hours) === 1 ? 'day' : 'days'})`;
