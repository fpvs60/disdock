package main

import (
	"crypto/subtle"
	"net"
	"net/http"
	"strings"
	"sync"
	"time"
)

const tokenLifetime = time.Hour

// Auth issues short-lived bearer tokens for OAuth2 client credentials (same flow the app already uses).
type Auth struct {
	mu      sync.Mutex
	clients func() []Client
	tokens  map[string]time.Time
	now     func() time.Time
}

func NewAuth(clients func() []Client) *Auth {
	return &Auth{clients: clients, tokens: map[string]time.Time{}, now: time.Now}
}

// Issue returns a token when the id/secret pair matches a configured client.
func (a *Auth) Issue(id, secret string) (string, bool) {
	want := hashSecret(secret)
	ok := false
	for _, c := range a.clients() {
		// Compare every client so timing does not reveal which ids exist.
		idOK := subtle.ConstantTimeCompare([]byte(c.ID), []byte(id)) == 1
		secretOK := subtle.ConstantTimeCompare([]byte(c.SecretSHA256), []byte(want)) == 1
		if idOK && secretOK && id != "" && secret != "" {
			ok = true
		}
	}
	if !ok {
		return "", false
	}
	token, err := randomHex(32)
	if err != nil {
		return "", false
	}
	a.mu.Lock()
	defer a.mu.Unlock()
	now := a.now()
	for t, exp := range a.tokens {
		if now.After(exp) {
			delete(a.tokens, t)
		}
	}
	a.tokens[token] = now.Add(tokenLifetime)
	return token, true
}

func (a *Auth) Valid(r *http.Request) bool {
	h := r.Header.Get("Authorization")
	if !strings.HasPrefix(h, "Bearer ") {
		return false
	}
	token := strings.TrimPrefix(h, "Bearer ")
	a.mu.Lock()
	defer a.mu.Unlock()
	exp, ok := a.tokens[token]
	if !ok {
		return false
	}
	if a.now().After(exp) {
		delete(a.tokens, token)
		return false
	}
	return true
}

func isLoopback(addr string) bool {
	host, _, err := net.SplitHostPort(addr)
	if err != nil {
		return false
	}
	if host == "localhost" {
		return true
	}
	ip := net.ParseIP(host)
	return ip != nil && ip.IsLoopback()
}

// loopbackHost rejects requests whose Host header is not local (defence against DNS rebinding).
func loopbackHost(r *http.Request) bool {
	host := r.Host
	if !strings.Contains(host, ":") {
		host += ":80"
	}
	return isLoopback(host)
}
