# deploy/

The source of truth for the deployment. ArgoCD reconciles everything here
except the database's host file (`postgres/compose.yaml`, which runs on the
node), and it is the only thing that changes the running stack: CI builds images
and writes an image tag here, and Argo does the rest. No workflow runs
`kubectl apply`.

## Layout

| Folder             | Reconciles                                             | Image                     |
| ------------------ | ------------------------------------------------------ | ------------------------- |
| `cluster/`         | the namespace, GatewayClass, Gateway and HTTPRoute      | —                         |
| `postgres/`        | the database's Service and endpoint, and the host's compose file | `mgo2-postgres`   |
| `gate/`            | the gate lobby                                          | `mgo2-gate-lobby-server`  |
| `account/`         | the account lobby                                       | `mgo2-account-lobby-server` |
| `game-lobby/`      | the ten lobby roles                                     | `mgo2-game-lobby-server`  |
| `gameplay/`        | the gameplay hosts                                      | `mgo2-gameplay-server`    |
| `http/`            | the HTTP API                                            | `mgo2-http`               |
| `dns/`             | the name server                                         | `mgo2-dns`                |
| `stun/`            | the port-check responder                                | `mgo2-stun`               |
| `argocd/`          | the Application objects themselves, not the workloads    | —                         |

Each service folder is a kustomization with exactly one `images:` entry, and
that entry's `newTag` is the only thing a deploy changes there. Ten lobby
deployments share one image, so they share one tag and move together.
`postgres/` is the exception: the database is the stock `postgres` image running
on the node rather than in the cluster, so the pin there is the `image:` line of
`migrate-job.yaml`, the migration image.

## How a change reaches the cluster

1. A commit lands on `main` and touches a service, a project it references, or
   something every image is built from.
2. That service's pipeline decides whether it is genuinely affected
   (`dotnet affected`, see `docs/CICD.md`), then builds, tests and publishes an
   image tagged with the commit SHA.
3. The pipeline's last step rewrites `newTag` in that service's
   `kustomization.yaml` and commits it. That is the whole deploy: one line in
   one folder, on `main`. A schema change has that same shape — the moving
   pin is `postgres`'s, the migration Job's image, which Argo runs before it
   syncs the workloads.
4. ArgoCD notices the commit and syncs the Application for that folder. Sync is
   automated and self-healing, so the folder and the cluster cannot drift.

The database is the one thing outside that loop. It is the stock image, so no
pipeline publishes it and a schema change never touches it; only a PostgreSQL
update does, and nothing Argo reconciles runs that: the container on the node
has to be pulled by hand. That is the price of the data outliving the cluster
— see [Upgrading PostgreSQL](#upgrading-postgresql).

Nothing in that sequence reads anything a previous run wrote. A run that failed
a week ago cannot stop this one, and two services never wait on each other.

## Bootstrap

ArgoCD is installed once, on the cluster, and then applies itself from here.

```sh
kubectl create namespace argocd
kubectl apply -n argocd -f https://raw.githubusercontent.com/argoproj/argo-cd/stable/manifests/install.yaml

# The one Application that is applied by hand. Everything else is its child.
kubectl apply -f deploy/argocd/root.yaml
```

ArgoCD excludes `EndpointSlice` from the resources it tracks by default, and
that exclusion has to go: the database's Service has no selector, so its
EndpointSlice is the only thing naming the host container. Without this, the
Application syncs the Service and silently leaves it with no endpoint.

```sh
kubectl --namespace argocd patch configmap argocd-cm --type merge --patch \
  '{"data":{"resource.exclusions":"- apiGroups:\n  - coordination.k8s.io\n  kinds:\n  - Lease\n"}}'
kubectl --namespace argocd rollout restart statefulset/argocd-application-controller
kubectl --namespace argocd rollout restart deployment/argocd-server deployment/argocd-repo-server
```

The patch keeps Argo's other exclusion, `Lease`, and drops only the network one.
It belongs here rather than in a manifest because `argocd-cm` is part of the
ArgoCD installation itself, like the Traefik override [below](#https-on-443).

`deploy/argocd/root.yaml` points at `deploy/argocd/applications`, whose children
are ordered by sync wave:

| Wave | Application  | Why                                                          |
| ---- | ------------ | ------------------------------------------------------------ |
| 0    | `mgo2-cluster`  | the namespace and Gateway API resources everything needs    |
| 1    | `mgo2-postgres` | the database's Service, which a server needs before it starts |
| 2    | the services    | the workloads, none of which may roll out before the schema is ready |

Three things are prerequisites and are deliberately **not** in this folder,
because they carry environment-specific values that do not belong in git:

- the `mgo2-secrets` Secret, which every deployment and the migration Job take
  their whole environment from. Its `DATABASE_CONNECTION_STRING` names the
  database by its Service (`Host=mgo2-postgres;Port=5432;...`), which is what
  pointed at the external instance before this folder had a database in it.
  Its `WEB_SERVICE_KEY` is the key the web (altmgo) sends to the HTTP API's
  `/web/...` routes, which let players change the dedicated servers' game
  settings; without it those routes answer 503;
- the `mgo2-postgres` Secret, which the database container alone reads:
  `POSTGRES_DB`, `POSTGRES_USER` and `POSTGRES_PASSWORD`. On the node it is
  written to `~/.mgo2-postgres.env`, which `postgres/compose.yaml` reads;
- the `mgo2-appsettings` ConfigMap, which every deployment mounts as
  `/app/appsettings.json`;
- the `mgo2-tls` Secret, which the HTTP API alone mounts, as the certificate its
  HTTPS port serves: `tls.crt` holding the PEM certificate and `tls.key` its
  private key. See [HTTPS on 443](#https-on-443).

Create them before the first sync, or the pods will not start. The two database
secrets have to agree on the database name and user: one initialises the server,
the other connects to it.

### Reloader

Those carry values that do not belong in this folder, so nothing Argo
reconciles can connect a change in them to the pods that mount them. Reloader
does: it watches ConfigMaps and Secrets and rolls the workloads that name them.

It is installed on the cluster once, the way ArgoCD itself is, and it is pinned
to a version for the same reason an image tag is:

```sh
helm repo add stakater https://stakater.github.io/stakater-charts
helm upgrade --install reloader stakater/reloader \
  --namespace reloader --create-namespace \
  --version 2.2.17 \
  --set reloader.reloadStrategy=annotations
```

`reloadStrategy=annotations` is not cosmetic. The default injects a hash of the
ConfigMap into the container's `env`, and the only `ignoreDifferences` that would
cover it is the whole `env` list — which would also stop Argo correcting every
variable this folder declares. The annotations strategy writes a single
annotation into the pod template instead, which an Application can ignore by
name without blinding itself to anything else.

### The seed tag

Each kustomization's `images:` entry is seeded with `newTag: latest`, because
the tag that is right for a service is the commit that last built it, and until
the pipeline has run once there is no such commit to write.

**Do not leave a `latest` in place.** While a folder still reads `latest`, that
service's deploy is not reproducible and Argo will happily redeploy whatever the
registry's `latest` points at. The pipeline replaces it with a commit SHA on its
first run — which is why the recommended order is: merge this change, let the
pipelines pin every folder, and only then apply `root.yaml`.

## HTTPS on 443

The HTTP API serves both ports a client can dial, from one process and the same
routes:

| Port | Served how      | Dialled by                                                        |
| ---- | --------------- | ----------------------------------------------------------------- |
| 80   | Kestrel, plaintext | the game console, whose HTTP client does not speak TLS        |
| 443  | Kestrel, TLS    | a browser — the patch launcher, the replays page, the API reference |

TLS is terminated in the pod rather than at an ingress, because the certificate
has to name the hostname a client dials and the deployment is the thing that
knows which hostname that is. The pair is mounted from the `mgo2-tls` Secret at
`/app/certs`, and `TLS_CERTIFICATE_PATH` and `TLS_CERTIFICATE_KEY_PATH` are the
whole switch: a deployment that mounts no Secret still starts
and serves port 80 alone, so HTTPS is opt-in per environment rather than a
second mode the server has to be told about.

Create the Secret from the PEM files the certificate was issued as:

```sh
kubectl create namespace mgo2
kubectl --namespace mgo2 create secret tls mgo2-tls \
  --cert=cert.pem --key=privkey.pem
```

Two things about the certificate itself are not this folder's to arrange. It has
to cover the hostname clients use — the current one names `mgo2pc.com` — and the
CA that issued it has to be trusted on the client, or a browser rejects the
connection even though the server is serving the pair correctly. The development
pair used on this cluster is issued by `mkcert`, whose root CA has to be
installed on each machine that dials 443.

### Why 443 is free for this Service

k3s's ServiceLB binds a LoadBalancer's port on the node, so a host port belongs
to exactly one Service at a time. On this cluster that was Traefik: its chart
published `websecure` as 443, which is why 443 answered Traefik's own default
certificate and never reached this API. The node's Traefik release is therefore
reconfigured through a `HelmChartConfig` at
`/var/lib/rancher/k3s/server/manifests/traefik-config.yaml`, which sets its
Service type to `ClusterIP` and stops publishing `websecure`. Traefik keeps
running and keeps serving the Gateway and the HTTPRoute inside the cluster, but
it no longer owns a host port; the HTTP API's LoadBalancer is the only claimant
of 443, and it already held 80.

That override lives on the node rather than in this folder because a
`HelmChartConfig` has to be in k3s's own manifest directory for the addon
controller to read it before it starts Traefik; a resource Argo applies cannot
configure the ingress controller Argo is reached through. It is one file, and
k3s reapplies it at every start.

### Renewing the certificate

Replace the Secret; the pod rolls and reads the new pair:

```sh
kubectl --namespace mgo2 create secret tls mgo2-tls \
  --cert=cert.pem --key=privkey.pem \
  --dry-run=client --output yaml | kubectl apply --filename -
```

Reloader watches it because the Deployment names it under
`secret.reloader.stakater.com/reload`, which is the same annotations strategy
the ConfigMap uses. Replacing the Secret without that annotation would change
the file under `/app/certs` without a restart, and Kestrel reads the pair once
at startup — so the mount being current is not the same as the listener being.

## Migrations

The schema is applied by the pipeline. `deploy/postgres/migrate-job.yaml` is an
Argo `PreSync` Job that runs the EF Core bundle from the `mgo2-migrate` image
against the running database, over the `DATABASE_CONNECTION_STRING` of
`mgo2-secrets`. Argo runs it before it syncs the database's Application. The sync
waves order only the first installation: afterwards every Application syncs on
its own, so two other things keep a server behind its schema:

- **The pipeline pins a server only after its migrations.** When a commit brings
  a new migration, `scripts/wait-for-migration-pin.sh` holds the pin of every
  database-backed server until `deploy/postgres` pins an image that carries it.
  It gives up after 15 minutes, and the server keeps its old pin.
- **A server waits at startup until no migration it was built with is pending**
  (`SchemaReadinessService`), because Argo may still sync the server first. It
  only reads which migrations were applied. Where the rollout surges, the old pod
  serves meanwhile; the gameplay servers are `Recreate`, so for them the wait is
  downtime, which is what the pipeline's half keeps short.

A pod that logs `Waiting for N migrations to be applied` is held by this: look at
the `mgo2-migrate` Job and at the Migration bundle workflow. The startup probe
restarts it after ten minutes, and it waits again.

The database does not restart for a schema change, and a sync
with no new migration is a no-op. The postgres pipeline pins the Job's image
beside `compose.yaml`, to the commit that built the bundle, and moves the
`mgo2.dev/migration-bundle` annotation of the database Service with it: Argo
starts a sync only when a tracked resource differs, and a hook is not one, so
without the annotation a new bundle would leave the Application Synced and the
Job would never run.

The database image is stock PostgreSQL and knows nothing about migrations, so
the Job is the only thing that applies them, including on a fresh data
directory: the first sync after one creates the whole schema.

### Upgrading PostgreSQL

A minor update is a pull on the node, and Argo does not apply it:

```sh
docker compose -f deploy/postgres/compose.yaml pull
docker compose -f deploy/postgres/compose.yaml up -d
```

A **major** version is not a pull. The data directory is
`/var/lib/postgresql/<major>/docker`, and the image **refuses to start** while
another major's directory sits under the mount. Upgrade by dump and restore,
from the node, while the old container still runs and with the servers not
writing:

```sh
docker exec mgo2-postgres pg_dump -U postgres -Fc mgo2 > ~/mgo2.dump
# change the image tag in deploy/postgres/compose.yaml, copy it to the node, then:
docker compose -f ~/mgo2-postgres/compose.yaml stop
docker run --rm -v mgo2-postgres-data:/v alpine \
  sh -c 'mkdir -p /v/old-pg18 && mv /v/18 /v/old-pg18/18'
docker compose -f ~/mgo2-postgres/compose.yaml up -d --wait
docker exec -i mgo2-postgres pg_restore -U postgres -d mgo2 --clean --if-exists < ~/mgo2.dump
```

The old data is kept in `old-pg18/` inside the volume. Rolling back is reverting
the tag and moving that directory back; delete it once the new version has been
serving for a while. This was done for 18 to 19 on 2026-12-10.

One consequence is worth stating plainly. **The migration runs while the old
pods are still serving.** Expand-then-contract is what keeps that from being a
breaking window.

The schema rules the migration has to obey:

1. **The servers never migrate, and cannot.** No server image carries the
   bundle. It lives in `mgo2-migrate`, and only the migration Job
   (and the `migrate` service of the compose files) runs it.
2. **The bundle is versioned with the commit that built it.** `mgo2-migrate`
   carries the EF Core bundle built from that revision, and `deploy/postgres/`
   pins the image tag, so the schema a release applies is the schema its code
   was built against.
3. **Expand, then contract.** During a rollout the old and new pod versions run
   side by side, so a schema change and the code that needs it cannot land in
   the same step if the old code would break:
   - *expand* — add the column, table or index. Nullable, or defaulted. Deploy.
   - *migrate the code* — read and write the new shape. Deploy.
   - *contract* — drop what no running version still needs. A later deploy.
4. **One database per service, and its migrations stay in that service's
   pipeline.** No service reads another's tables, so no migration here has to
   coordinate with another service's release.

## Changing the ConfigMap

Editing `mgo2-appsettings` does nothing on its own. Argo has no view of it, every
mount is a `subPath` that kubelet never refreshes, and each server reads its
options once at startup — so a pod only takes a new file by being replaced.

Reloader is what replaces it. Write the change and wait:

```sh
kubectl create configmap mgo2-appsettings --namespace mgo2 \
  --from-file=appsettings.json=appsettings.json \
  --dry-run=client --output yaml | kubectl apply --filename -
```

Each workload rolls if, and only if, its Deployment names the ConfigMap:

```yaml
configmap.reloader.stakater.com/reload: "mgo2-appsettings"
```

All eighteen do, so a change to any value is a rollout of the whole stack — the
ten lobbies included, and a lobby with players in it closes its listener,
refuses anyone new and waits for the players it has, up to its six hour grace
period. The trigger is the ConfigMap rather than the setting, so a key only the
name server reads still restarts the lobbies. Splitting the ConfigMap per service
is what narrows that.

Three things worth knowing:

- **Whitespace counts.** Reloader hashes the ConfigMap's data, so reindenting the
  document rolls the stack exactly as a changed value does.
- **The annotation sits on the Deployment's metadata, not its pod template.**
  Adding it, or moving it, rolls nothing by itself.
- **Reloader restarts by writing into the pod template**, which is a manifest
  Argo owns. Every Application holding a workload therefore ignores the one path
  it writes, and sets `RespectIgnoreDifferences=true` so a sync cannot strip it
  again. The pointer names the annotation rather than the pod template, so Argo
  still corrects everything else about it.

### Why every workload sets `revisionHistoryLimit: 2`

A Deployment never edits its ReplicaSet. Any change to `.spec.template` — the
image, an env entry, or an annotation — changes the template's hash and the
Deployment creates a new ReplicaSet named after it, scaling the old one to zero
rather than deleting it. That is how a rollback works, so the old ones are kept
on purpose, up to `spec.revisionHistoryLimit`.

Reloader makes those revisions cheap to create and impossible to avoid: every
ConfigMap change writes an annotation into the pod template, which is a template
change like any other, and Argo's `ignoreDifferences` means it stays there
instead of being reverted. So each `kubectl apply` of `mgo2-appsettings` leaves
behind a scaled-to-zero ReplicaSet, and a reindent of the JSON leaves one behind
too.

Two is the compromise. The default ten accumulates a revision per reload across
all eighteen workloads, which buries the objects in `kubectl get rs` without
holding anything the git history does not already hold better; zero would leave
no way back at all from a bad rollout, and `kubectl rollout undo` is the fastest
remedy when one goes wrong mid-deploy. Everything further back is a revert of a
commit, which is where the history was worth having all along.

## Source addresses and the load balancer

A pod behind a proxying load balancer sees the load balancer's address, not the
console's. `TcpServerBase` reads the address off the accepted socket and puts it
in `TcpSession.RemoteAddress`, so the question is not how to read it but whether
anything has already rewritten it. The answer differs per service, and the three
cases below are not interchangeable.

### TCP — `externalTrafficPolicy: Local`

Every TCP Service here sets `externalTrafficPolicy: Local`. With the default
`Cluster`, kube-proxy masquerades the traffic and the pod sees the load
balancer. With `Local`, a node forwards only to its own pods and does not
masquerade, so `RemoteAddress` is the console's real address. The Kubernetes
reference states the trade exactly: *preserves the source IP … by routing only to
endpoints on the same node … (dropping the traffic if there are no local
endpoints).*

That is the whole cost, and it is a real one. So each Local Service's Deployment
carries what makes the drop window as small as it can be made:

| Setting | What it prevents |
| --- | --- |
| `startupProbe` | The pod is Ready before it has bound, so the LB sends to a listener that is not there yet. **The most important one.** A `startupProbe` rather than a `readinessProbe`: both keep the pod out of the endpoints until the port is bound, but the startup probe is polled until it passes once and then stops. A readiness probe is polled for the life of the pod, and on these servers each poll is a `tcpSocket` connect that `TcpServerBase` accepts, logs and then reads zero bytes from — a connection and a disconnection every period, forever, from a client that does not exist. |
| `maxUnavailable: 0` | The rollout taking the ready count below the serving count. |
| `maxSurge: 1` | Nothing. `25%` of one replica rounds to zero, so the surge a Local rollout depends on would not happen at all. |
| `minReadySeconds: 10` | The old pod dying before the LB has health-checked the new pod's node. |
| `topologySpreadConstraints` | Replicas sharing a node, and so sharing its exposure. |

`healthCheckNodePort` is allocated automatically and is what tells the LB to stop
sending to a node with no local endpoint; the OVHcloud CCM wires up the
health monitor for it when the policy is `Local`.

Two things this does **not** give you, both from the upstream sources rather than
from here:

- **It narrows the race; it does not close it.** The window between the last pod
  on a node terminating and the LB noticing still exists. Kubernetes 1.26's
  ProxyTerminatingEndpoints closes most of it — kube-proxy routes to terminating
  pods by readiness and fails the health check port when a node has only
  terminating pods — so **the cluster must be 1.26 or newer** for this to hold.
- **Replicas still need to fit the nodes.** With one replica, a node failure is
  an outage, and `Local` does not change that. `topologySpreadConstraints` only
  helps once there is more than one.

Verify the return path once, on a real console, before trusting it: with `Local`
the pod replies to the console directly rather than through the load balancer,
and the AWS equivalent has a documented history of asymmetric-routing failures
that look exactly like an application bug.

### UDP gameplay — no load balancer at all, because it is the host and not only a relay

The peer descriptor really is built **client-side** at `0x9444BC` from the port
check result, so for a *relay* the server never has to see the raw address. The
gameplay host is not only a relay, and that is where the reasoning stopped
short. It is the peer in the session it is hosting, and both ends file the
session under the exact `address:port` a datagram arrived from: the console's
receive loop compares the source against `session+0x2c..0x30` at `0x262880`, and
`PeerSessionService` keys its dictionary the same way.

Under `Cluster` the proxy rewrites the source, so the session provisioned from
the handshake is filed under one endpoint and the next datagram arrives from
another. The lookup misses, the session key is never derived, and every frame
after the handshake is logged `Undecodable datagram` — which is what a join
failure looks like from the console's side, as a hang and then a refusal to
connect to the host. Nothing errors, so this reads as a crypto problem and not as
a routing one.

**`Local` does not fix it on this cluster, and assuming it does is what broke
the host.** `externalTrafficPolicy: Local` controls kube-proxy's masquerading; it
does not undo what a proxying hop already rewrote. The load balancer here is
k3s's own ServiceLB, which is `klipper-lb` — a userspace proxy running in a pod
that takes `hostPort`. The datagram reaches it carrying the console's real
address, and it forwards to the backend from a fresh socket, so the gameplay pod
would see *the proxy's* address and an ephemeral port, under `Local` exactly as
under `Cluster`.

That is the same failure the port check has, and it has the same answer, so the
gameplay host is on the node's own network:

- `hostNetwork: true`, so a datagram arrives with the console's real address and
  port, and the reply leaves from the address and port the console dialled;
- `dnsPolicy: ClusterFirstWithHostNet`, without which it loses cluster DNS;
- a headless Service, so there is no virtual IP and nothing to proxy through;
- `type: Recreate`, not `RollingUpdate`: the pod owns the host's 5731, so a
  surge would start the replacement while the old pod still holds the port.

Two consequences worth stating plainly:

- **A rollout is a short outage, not a seamless one.** The pod binds the node's
  own port, so the replacement cannot start until the old one releases it. With
  one replica on one node there is no surge available to avoid that. What keeps
  it short is the 5s `preStop` sleep and the six-hour `terminationGracePeriod`,
  so a match in progress drains instead of being cut. **A second node is the
  only thing that would make this outage-free** — not a load balancer.
- **The public address is the node's, and that is stable.** The port forward on
  the router points at the node rather than at a pod, so `89.129.16.203:5731`
  stays valid across rollouts and clients never re-dial a different endpoint.

`clusterIP` is immutable, so this Service cannot be moved to or from a
LoadBalancer by a patch. ArgoCD fails the sync with `spec.clusterIPs[0]: Invalid
value: "None": may not be set to 'None' for LoadBalancer services`, retries five
times, and then leaves the Application `OutOfSync` indefinitely — self-heal
retries the same patch forever. Changing it means deleting the Service by hand
and letting Argo recreate it.

### The name server — `Cluster`, deliberately

It answers queries and has no use for the console's address, so a proxying load
balancer costs it nothing. `tools/check_deploy_source_addresses.py` keeps the two
apart, and that separation is the thing worth preserving: the day the gameplay
host stops keying sessions by source endpoint, this goes back to `Cluster`.

### The port check — not behind a load balancer at all

`stun/` is the exception, and it is the reason the other two cases can be simple.
MAPPED-ADDRESS is how the console learns its own public address, and a proxying
load balancer hands the datagram over on a port of its own — so the responder
would observe the load balancer as the console, every player would be given the
same address, and peer to peer would fail **silently**, as the "Adjusting port
settings" hang `docs/STUN.md` describes.

`externalTrafficPolicy: Local` does not rescue it. The pod would see the right
address, but its reply would leave from the pod rather than from the address the
console dialled, and the console identifies the responder by where an answer came
from. So the responder runs on the node's own network instead:

- `hostNetwork: true`, so the datagram arrives with the console's real address
  and port and the reply leaves from the address the console dialled;
- `dnsPolicy: ClusterFirstWithHostNet`, without which it loses cluster DNS;
- a `nodeSelector` on `mgo2.io/stun-node`, because the node is chosen by whoever
  owns the public address, not by the scheduler;
- `type: Recreate`, not `RollingUpdate`: the pod owns the host's ports, so a surge
  would start the replacement while the old pod still holds 3478.

Two consequences worth stating plainly:

- **The console is reached by a DNS A record pointing at that node's public IP.**
  There is no load balancer, so there is nothing to hand out a stable address.
- **There is no invisible failover.** The pod rescheduling onto another labelled
  node changes the address the console is told, so the A record has to change
  with it. A second responder needs a second address and a second record. A
  health check cannot fix this, because there is no load balancer left to ask.

`STUN_SECONDARY_ADDRESS` is the second address a change-address request is
answered from, and without one a restricted-cone NAT is read as a full-cone one
— which passes the console's check and then fails to connect, so it is a worse
failure than it looks. It has to be a second address of the same node
(`ip addr add …`), which does not survive a reboot and so wants a node bootstrap
script rather than a manifest here.

### The gameplay reply source port — already correct on the host network

This section used to claim that the pod's socket is "bound but never connected,
so Linux picks an ephemeral source port for every send", and that the reply
therefore needed an nftables pin. **That is wrong, and the pin built for it is
not needed on the topology this host now runs.**

A UDP socket that is `bind()`-ed but never `connect()`-ed sends *from its bound
port*. The kernel only picks an ephemeral port for a socket that has never been
bound. `GameplayServerService` binds
`new UdpClient(new IPEndPoint(IPAddress.Any, port))` and sends with
`UdpClient.Send`, which is exactly the bound case. Measured on the node:

```python
s = socket.socket(socket.AF_INET, socket.SOCK_DGRAM)
s.bind(("0.0.0.0", 45999))     # never connect()
s.sendto(b"x", ("127.0.0.1", 45999))
```

```
127.0.0.1.45999 > 127.0.0.1.45999: UDP, length 1     (x3, all from 45999)
```

Every datagram left from the bound port. The pod's replies already leave from
5731, which is what the console matches on.

What *did* need a pin was the pod-network topology, for a different reason
entirely: flannel's masquerade, not the socket.

```
-A FLANNEL-POSTRTG -s 10.42.0.0/16 ! -d 224.0.0.0/4 -j MASQUERADE --random-fully
```

`--random-fully` rewrites the source *port* of anything leaving the pod CIDP, so
a correct 5731 was randomized on the way out. On `hostNetwork` there is no
flannel masquerade at all and the reply leaves the node untouched.

So the pin is a **pod-network-only** workaround. It is not installed on this
node and nothing here needs it:

```bash
sudo nft list table ip mgo2_gameplay   # absent, and that is correct
```

If the gameplay host ever goes back to the pod network, the pin becomes
necessary again, and it is still a **host** concern rather than a workload one:

- `/etc/nftables.d-mgo2-gameplay.nft` holds the rule, and
  `/etc/systemd/system/mgo2-gameplay-nft.service` loads it at boot
  (`Before=k3s.service`, so the pin is in place before any pod sends);
- it matches `udp dport 5731`, not `udp sport 5731` — the destination port is
  the console's, and the source port is what flannel randomizes;
- it runs at `srcnat - 10`, before flannel, or the pin is applied and then
  randomized away;
- `nft -f` **adds** to an existing table rather than replacing it, so delete the
  table first (`sudo nft delete table ip mgo2_gameplay`) or use
  `systemctl restart`, whose `ExecStop` does it.

`tools/check_gameplay_reply_source.py` asserts that rule is present and loaded,
so it **fails by design** on the `hostNetwork` topology, where the rule is
correctly absent. Read its failure as "this rule is missing", not as "this host
is broken"; the topology that needs it is not the one deployed.

## Rolling back

Point `newTag` at the previous commit's SHA and commit it. That is the entire
operation, and it works because every image the cluster has ever run is still
pinned to the commit that produced it.

For a schema change, rolling the image back is not enough: migrations are
forward-only. The rollback for a breaking change is the next migration — which
is the reason for the expand/contract rule above, rather than a down script.

## Keeping the node's disk

Nothing in this folder keeps the **node**'s disk from filling. Every commit that
reaches a service publishes an image, Argo pulls it, and the layers of every
build the cluster has ever run stay on the card afterwards. A 58G node that
starts clean is back to 83% full inside a fortnight, and what fills it is not a
log file or a packet capture — it is container images. The two together are
about 130MB, which is a rounding error against the 26GB of snapshots they sit
beside. Diagnosing that by deleting logs is the wrong half of the answer.

`.github/workflows/purge-images.yml` bounds the **registry**. Nothing bounds the
**node**, and neither substitutes for the other: a registry that still holds a
version is precisely what makes pruning the node safe.

`node/` is the node's half. It is not reconciled by Argo — there is nothing to
apply — and it is deliberately absent from the table above for that reason.
`postgres/compose.yaml` is the other host-side file, kept beside the Service it
feeds rather than here.

| File                      | Role                                              |
| ------------------------- | ------------------------------------------------- |
| `node/prune-images.sh`    | the prune, as an idempotent script               |
| `node/prune-images.service` | runs it as root, output to the journal           |
| `node/prune-images.timer`  | nightly, off-peak, catching up after downtime   |

Install, on the node:

```sh
sudo install -m 0755 node/prune-images.sh /usr/local/sbin/prune-images
sudo install -m 0644 node/prune-images.{service,timer} /etc/systemd/system/
sudo systemctl daemon-reload && sudo systemctl enable --now prune-images.timer
```

Each step removes only what a running workload cannot want:

- `crictl rmi --prune` removes **only** images no container references, so an
  image a running pod started from stays on disk and a rollout in flight is not
  disturbed;
- `docker builder prune --filter until=168h` keeps a week of build cache. An
  unfiltered prune throws away cache a build published minutes ago and makes the
  next one cold, which on this node is minutes rather than seconds;
- `docker image prune` is left unfiltered so it removes only **dangling** images
  — the untagged residue of a retag — and never an image a stopped container
  still names. An unattended nightly job has no business removing something a
  compose stack expects to start tomorrow. This is the same prune
  `scripts/install-linux-macos.sh` already runs.

A missing runtime is skipped, not fatal: the unit orders itself after both
`k3s.service` and `docker.service` but requires neither, so a node running only
one of them still gets that half pruned.

[Rolling back](#rolling-back) survives all of this. It is a `newTag` edit and a
commit, it works because every image the cluster has run is pinned in git, and a
pruned node costs that rollback one pull it would otherwise have skipped.

## What is not here

- **No `latest` in a deployed tag.** The registry may still carry `latest`
  for convenience; nothing in this folder names it.
- **No CI step that applies anything.** The pipelines stop at a commit.
- **No `kubectl.kubernetes.io/restartedAt` annotations.** They used to be how a
  rollout was forced from the outside; changing a tag now does that, and a
  static annotation would only be drift. The one annotation written into a pod
  template is the exception, and it is ignored by name in every Application that
  holds a workload — see [Changing the ConfigMap](#changing-the-configmap).
- **No load balancer in front of the port check**, and none to be added — see
  [Source addresses and the load balancer](#source-addresses-and-the-load-balancer).
- **No workload in `node/`.** It is a systemd timer on the host, not something
  Argo reconciles, and it is in this folder only so the node's half of the image
  lifecycle is versioned beside the registry's half.

## Checking this folder

`tools/check_deploy_source_addresses.py` parses every manifest and asserts
the invariants the source-address decisions depend on: each Service's traffic
policy matches what its protocol allows, each Local Service has the probe and
rollout settings that make `Local` survivable, and the port check is host-networked
on a chosen node.

It exists because there is no `kubectl` in the loop to say so, and because one of
these files briefly carried two `dnsPolicy` keys — PyYAML takes the last silently,
so the wrong one would have taken effect and nothing would have reported it. The
loader it uses rejects a repeated key for that reason.

```sh
python tools/check_deploy_source_addresses.py
```

Wire it into the pipeline if these manifests ever stop being reviewed by a human
who already knows all this.
