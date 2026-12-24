// Reads the plugin REST addresses. Ids are from Rock's sample data; a missing record must fail the same way on both sites.
const { mask, browse } = require('../lib');
const paths = [
    '/api/ChannelItems/1', '/api/ChannelItem/1', '/api/sermonfeed/x', '/api/qr/abc',
    '/api/GroupApp/GroupList/', '/api/GroupApp/GetGroup/29', '/api/GroupApp/GetGroupMembers/29', '/api/GroupApp/AttendanceSchedules/29', '/api/GroupApp/Attendance/29/2013-04-02',
    '/api/account/profile', '/api/account/family', '/api/oauth/profile', '/api/oauth/family',
    '/api/groupmanager/homegroups/25/85383'
];

module.exports = base => browse(base, async (page, context) => {
    for (const path of paths) {
        const answer = await context.request.get(base + path, { timeout: 60000 });
        const type = (answer.headers()['content-type'] || '').split(';')[0];
        const body = await answer.body();
        console.log(`${path}: ${answer.status()} ${type} ${/json|text|xml/.test(type) ? mask(body.toString()).replace(/"StackTrace":"[^"]*"/g, '"StackTrace":""').replace(/\s+/g, ' ').slice(0, 1500) : body.length + ' bytes'}`);
    }
});
