// Custom workflow actions on made-up data. Nothing is kept.
const { probe } = require('../lib');
module.exports = async base => console.log((await probe(base, 'actions.aspx')).trimEnd());
