# Notify
Service for sending  SMS and email

## SMS providers

Notify sends SMS through registered `ISmsProvider` implementations:

- SmsIr
- KavehNegar
- Faraz SMS ([https://farazsms.com](https://farazsms.com))

### Faraz SMS

Official Faraz SMS support uses the REST API documented at [https://docs.farazsms.com](https://docs.farazsms.com).

- Website: [https://farazsms.com](https://farazsms.com)
- API base URL: `https://api.farazsms.com`
- Authentication header: `Api-Key` (case-sensitive)
- Simple SMS: `POST https://api.farazsms.com/ws/v1/sms/simple`
- Pattern / OTP SMS: `POST https://api.farazsms.com/ws/v1/sms/pattern`

Configure the provider in `appsettings.Development.json`:

```json
"Features": {
  "Sms": {
    "FarazSms": {
      "apiKey": "<API_KEY>",
      "lineNumber": "<line_number>"
    }
  }
}
```

`FarazSmsProvider` is registered in DI as the keyed `ISmsProvider` named `FarazSmsProvider`. Simple text messages are sent with `SendAsync`. Pattern and OTP messages can be sent with `SendPatternAsync`.
