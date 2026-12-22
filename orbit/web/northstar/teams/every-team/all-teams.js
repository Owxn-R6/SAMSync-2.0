// Every team, in the order the menu shows them. A new team gets its own folder, then goes in this list and in index.html
/* ============================================================ TEAMS: one page per team, same layout for every team */
// TO ADD A TEAM: copy another team's folder and change its team.js (a new k, name and colours), list the file in index.html above this one, add it to the list below,
// and add its k to Teams in OrbitStore.cs, or nobody can be given access to it. The menu, Briefing, Team actions, People & access and How ORBIT works all follow this list
const TEAMS = [TEAM_TECHNICAL, TEAM_INTELLIGENCE, TEAM_DELIVERY, TEAM_DEX, TEAM_JOURNEY, TEAM_FINOPS];
// Never change a team's k (its short key) once people are using it: people's access is saved with it
const teamOf = (k) => TEAMS.find((T) => T.k === k);
