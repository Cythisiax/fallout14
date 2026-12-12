# #Cythisiax Added - text for the Sentry Bot threat scan
sentrybot-scan-contacts = { $count ->
    [one] 1 contact detected
   *[other] { $count } contacts detected
}
sentrybot-scan-none = Scan complete, no hidden contacts
