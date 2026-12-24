// Scheduled jobs on made-up data. Nothing is kept or sent.
const { probe } = require('../lib');
module.exports = async base => console.log((await probe(base, 'jobs.aspx')).trimEnd());
