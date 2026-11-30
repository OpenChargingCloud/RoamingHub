import './styles/app.scss';

// FontAwesome: the CSS ends up in the extracted stylesheet, the referenced
// font files become hashed assets below /assets/.
import '@fortawesome/fontawesome-free/css/fontawesome.css';
import '@fortawesome/fontawesome-free/css/solid.css';

import { html } from '@node/view';
import { followAcrossTheCache, nodeMenu, startNode } from '@node/start';

import { configurationPage }      from './pages/configuration';
import { ocpiPage }               from './pages/ocpi';
import { peersPage }              from './pages/peers';
import { poiHome, poiListPages }  from './pages/poi';
import { poiEntityPages }         from './pages/poiEntities';
import { trafficPage }            from './pages/traffic';
import { traffic }                from './traffic/store';

import { messageServerPage }    from '@node/connecting/pages/messageServer';
import { connectionsPage }      from '@node/connecting/pages/connections';
import { clientTrustPage }      from '@node/connecting/pages/clientTrust';
import { webSocketLoginsPage }  from '@node/connecting/pages/webSocketLogins';
import { setConnectionsResource, setLoginServer, setNodeNoun, setNodeTraits, setStationsResource } from '@node/connecting/settings';

// The roaming partners - CPOs and EMSPs - connect over a WebSocket or SSH to
// the WebSocket server of OCPI, and this hub connects to partners. A partner
// that connects is written down twice, as everybody who connects to a node
// is: as a connection of the type "CPO" or "EMSP", which lets it in, and as a
// login, which says what it signs in with. Both are drawn by the pages every
// node with a WebSocket server draws them with - WWCP_Node's connecting/ -,
// told here that they are a hub's: below "/configuration/ocpi-server", at the
// resource "partners", as an EMSP has them, and of roaming partners, which
// speak OCPI and know nothing of OCPP's security profiles.
setConnectionsResource('partners');
setStationsResource('partners');
setNodeNoun('roaming hub');
setNodeTraits({ oneNodePerOCPPVersion: false, isConnectedTo: true, connectsDown: false,
                examples: { description: 'CPO 01, a roaming partner', url: 'wss://hub.example.org:2357/cpo-01' } });
setLoginServer({
    root:              '/configuration/ocpi-server',
    page:              '/configuration/ocpi-server',
    loginsPage:        '/configuration/ocpi-server/logins',
    trustPage:         '/configuration/ocpi-server/trust',
    login:             'roaming partner',
    logins:            'roaming partners',
    who:               'a CPO or an EMSP, a roaming partner of this hub',
    example:           'cpo-01',
    describedAs:       'CPO 01',
    protocol:          'OCPI',
    icon:              'fa-tower-broadcast',
    securityProfiles:  false,
    sshChannels:       false,
    allowedOf:         Server => (Server as { configuration?: { clientAuthentication?: ('httpAuthWithoutTLS' | 'httpAuthOverTLS' | 'tlsClientCertificate')[] } }).configuration?.clientAuthentication ?? []
});

// What a hub has pages for beside what every node has: the traffic between its
// peers, and the peers themselves. The sign-in, the log, the name servers, the
// time servers, the certificate store, the frame and following the log while
// somebody it is for is signed in are every node's - see WWCP_Node's start.ts.
//
// The traffic has a stream of its own and is not followed there: it is behind
// its own permission, it can run at a rate the event log never does, and
// nothing outside its page shows it. It opens and closes with that page.
startNode({

    name:  'RoamingHub',
    icon:  'fa-circle-nodes',

    // The traffic first, and not the configuration: a hub is configured a few
    // times in its life and read all day, and what somebody walks up to it
    // with is "are these two seeing each other?". "/" opens the first entry
    // somebody may open - the traffic for whoever may read it, and the
    // configuration for a viewer, who may see what this hub is but not what
    // went between its peers.
    //
    // Each entry carries what its page asks for. A role from the
    // configuration file may read the configuration and not the store, or
    // the name servers and not the peers; the viewer, the hub and the
    // administrators read all of them, so for them nothing is hidden, and
    // the node's support reads none of them.
    menu: [
        { path: '/traffic',  label: 'Traffic',  icon: 'fa-right-left',  permission: [ 'traffic:read' ] },
        nodeMenu.configuration([
            nodeMenu.dns,
            nodeMenu.nts,
            nodeMenu.ssh,
            nodeMenu.certificates,
            nodeMenu.identities,
            // What the web interface shows over HTTPS, where the "web"
            // section says "tls": { "certificate": "store" } (POI3-ISSUES.md S13).
            nodeMenu.serverIdentities,
            { path: '/configuration/ocpi',          label: 'OCPI',   icon: 'fa-plug',       permission: [ 'configuration:read' ] },
            { path: '/configuration/ocpi/partners',  label: 'Peers',  icon: 'fa-handshake',  permission: [ 'peers:read' ]         },
            // Who may connect as a roaming partner over a WebSocket or SSH, and
            // with what - and whom this hub connects to.
            { path: '/configuration/ocpi-server',         label: 'Partners that connect',  icon: 'fa-tower-broadcast',  permission: [ 'partners:read' ]     },
            { path: '/configuration/ocpi-server/logins',  label: 'WebSocket logins',       icon: 'fa-users-gear',       permission: [ 'partners:read' ]     },
            { path: '/configuration/ocpi-server/trust',   label: 'Accepted chains',        icon: 'fa-user-shield',      permission: [ 'certificates:read' ] },
            { path: '/configuration/connections',         label: 'Connections',            icon: 'fa-network-wired',    permission: [ 'partners:read' ]     }
        ]),
        nodeMenu.logs,
        // Last, so that "/" still opens what somebody signed in looks after. Open to
        // everybody, as the POI API is: see pages/poi.ts.
        { path: poiHome,  label: 'Points of interest',  icon: 'fa-map-location-dot',  permission: () => true }
    ],

    pages: {

        '/traffic':                       trafficPage,

        '/configuration':                 configurationPage,
        '/configuration/ocpi':            ocpiPage,
        // The path stays "partners" - it is what the JSON API calls them, and
        // what the other four components call the same page. Only the word on
        // the screen is "peers", because that is what they are to a hub.
        '/configuration/ocpi/partners':   peersPage,

        '/configuration/ocpi-server':         messageServerPage,
        '/configuration/ocpi-server/logins':  webSocketLoginsPage,
        '/configuration/ocpi-server/trust':   clientTrustPage,
        '/configuration/connections':         connectionsPage

    },

    // The roaming networks this hub serves, and what they hold: at the URLs of the
    // POI API's lists and entities, below /poi, where a browser opening one of them
    // gets its page.
    publicPages: { ...poiListPages, ...poiEntityPages },

    signIn: {
        line: 'Sign in to look after this hub: its peers, what went between them, and its log.'
    },

    // The certificate store in the node's words, but for what a hub keeps and
    // nothing here uses yet: a client root, and the TLS identity it will
    // show a server that asks who it is - on the Identities page, as every
    // certificate with a private key is. A hub keeps no server identity, so
    // it has no Server identities page in its menu. A hub has no session to
    // choose a certificate for, so no row says what it was chosen for.
    certificates: {
        hints: {
            believes:     html`Trust anchors. Every switched-on root of a kind is believed at once. A TLS root vouches
                               for the time servers and the name servers it is kept for, beside the roots of the
                               machine this hub runs on. A client root is what a client connecting to this hub will
                               have to chain to - kept, and used by nothing here yet.`,
            presents:     html`A TLS identity, with its private key: who this hub is to a server that asks - kept,
                               and used by nothing here yet.`,
            unencrypted:  html`can take the TLS identity kept there for this hub.`
        }
    }

});

// The traffic's stream is let go of, like the log's, while the page waits in
// the browser's back/forward cache, and opened again when it is shown - see
// TrafficStore.pause().
followAcrossTheCache(window, traffic);
