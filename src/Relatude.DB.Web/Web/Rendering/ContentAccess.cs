using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using Microsoft.AspNetCore.Mvc.ModelBinding.Validation;

namespace Relatude.DB.Web.Rendering;

public static class ContentHttpContextExtensions {
    /// <summary>The content the request's URL addresses, or null. Also null when content rendering is not added.</summary>
    public static ContentMatch? GetContentMatch(this HttpContext http) =>
        http.RequestServices.GetService<ContentResolver>()?.GetContent(http);

    /// <summary>The request's content node as <typeparamref name="T"/>, or null.</summary>
    public static T? GetContent<T>(this HttpContext http) where T : class =>
        http.GetContentMatch()?.Content as T;
}

/// <summary>Binds a parameter to the request's content node, or to the whole <see cref="ContentMatch"/>. Null when there is none of that type.</summary>
[AttributeUsage(AttributeTargets.Parameter | AttributeTargets.Property)]
public sealed class FromContentAttribute() : ModelBinderAttribute(typeof(ContentModelBinder));

internal sealed class ContentModelBinder : IModelBinder {
    public Task BindModelAsync(ModelBindingContext bindingContext) {
        var match = bindingContext.HttpContext.GetContentMatch();
        object? value = bindingContext.ModelType == typeof(ContentMatch) ? match : match?.Content;
        if (value == null || !bindingContext.ModelType.IsInstanceOfType(value)) return Task.CompletedTask;
        bindingContext.Result = ModelBindingResult.Success(value);
        // validation would enumerate the node's relation ends and read every related node
        bindingContext.ValidationState[value] = new ValidationStateEntry { SuppressValidation = true };
        return Task.CompletedTask;
    }
}
