// Loads the compiled Windows helper. A missing build is not fatal: the app
// falls back to Explorer's own paste and says so in settings.
'use strict';
const path = require('path');
module.exports = require(path.join(__dirname, 'build', 'Release', 'winpaste.node'));
